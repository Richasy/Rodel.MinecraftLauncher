// Copyright (c) Richasy. All rights reserved.

using Rodel.MinecraftLauncher.Core.Storage;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Enumeration;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Rodel.MinecraftLauncher.Core.Application;

public sealed class JobService(LauncherPaths paths)
{
    private const int IndexSchemaVersion = 1;
    private const int MaximumCachedDirectories = 16;
    private static readonly ConcurrentDictionary<string, JobDirectoryCache> SummaryCaches = new(StringComparer.Ordinal);

    private string FilePath(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _))
            throw new ArgumentException("Invalid job identifier.");
        return Path.Combine(paths.JobsDirectory, id + ".json");
    }

    /// <summary>Reads one task, observing owner liveness and independently reporting sidecar failures.</summary>
    public JobStatus Get(string id) => Get(id, refreshOnExit: true);
    private JobStatus Get(string id, bool refreshOnExit)
    {
        var file = FilePath(id);
        JobStatus state;
        using (var document = JsonFiles.ReadDocument(file))
            state = JobStatus.FromDocument(document.RootElement);
        var progressFile = Path.ChangeExtension(file, ".progress");
        if (File.Exists(progressFile))
        {
            try
            {
                using var progressDocument = JsonFiles.ReadDocument(progressFile);
                state.AdditionalData.Remove("progress");
                state = state with { Progress = LauncherProgress.FromDocument(progressDocument.RootElement) };
            }
            catch (Exception ex) when (IsUnreadable(ex))
            {
                state.AdditionalData.Remove("progressWarning");
                state = state with { ProgressWarning = ex.Message };
            }
        }

        if (state.Status == "running")
        {
            if (!HasOwnerIdentity(state.ProcessId, state.ProcessStartUtc))
            {
                state.AdditionalData.Remove("activityUnknown");
                state.AdditionalData.Remove("ownerWarning");
                state = state with { ActivityUnknown = true, OwnerWarning = "The running job has an incomplete process identity." };
            }
            else if (!HistorySummaryCache.IsProcessAlive(state.ProcessId, state.ProcessStartUtc))
            {
                // The owner may have atomically saved its final result after our first read.
                if (refreshOnExit)
                    return Get(id, refreshOnExit: false);
                state = state with { Status = "interrupted" };
            }
        }

        if (state.Status == "queued")
        {
            var ownerFile = file + ".owner";
            (bool Present, int? ProcessId, string? ProcessStartUtc) owner;
            try
            {
                owner = ReadOwnerIdentity(ownerFile);
            }
            catch (Exception ex) when (IsUnreadable(ex))
            {
                state.AdditionalData.Remove("activityUnknown");
                state.AdditionalData.Remove("ownerWarning");
                state = state with { ActivityUnknown = true, OwnerWarning = ex.Message };
                return state;
            }

            if (owner.Present && !HasOwnerIdentity(owner.ProcessId, owner.ProcessStartUtc))
            {
                state.AdditionalData.Remove("activityUnknown");
                state.AdditionalData.Remove("ownerWarning");
                state = state with { ActivityUnknown = true, OwnerWarning = "The dispatched job has an incomplete process identity." };
                return state;
            }

            if ((!owner.Present || !HistorySummaryCache.IsProcessAlive(owner.ProcessId, owner.ProcessStartUtc)) && DateTimeOffset.TryParse(state.CreatedAt, out var created) && DateTimeOffset.UtcNow - created > TimeSpan.FromSeconds(30))
            {
                if (refreshOnExit)
                    return Get(id, refreshOnExit: false);
                state.AdditionalData.Remove("canResume");
                state.AdditionalData.Remove("recoveryStrategy");
                state = state with { Status = "interrupted", CanResume = true, RecoveryStrategy = "restart-not-started" };
            }
        }

        return state;
    }

    private static bool IsUnreadable(Exception ex) => ex is IOException or InvalidDataException or System.Text.Json.JsonException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or FormatException;
    /// <summary>Lists task states and reports each unreadable task without discarding other entries.</summary>
    public IReadOnlyList<JobStatus> List()
    {
        var result = new List<JobStatus>();
        if (!Directory.Exists(paths.JobsDirectory))
            return result;
        foreach (var file in Directory.EnumerateFiles(paths.JobsDirectory, "*.json"))
        {
            try
            {
                result.Add(Get(Path.GetFileNameWithoutExtension(file)));
            }
            catch (Exception ex) when (IsUnreadable(ex))
            {
                result.Add(new() { Id = Path.GetFileNameWithoutExtension(file), Status = "unreadable", Path = file, Error = ex.Message, ActivityUnknown = true });
            }
        }

        return result;
    }

    /// <summary>Lists observed task lifecycle summaries without loading completed result payloads, failure trees, or extension fields.</summary>
    public IReadOnlyList<JobStatus> ListSummaries()
    {
        var directory = paths.JobsDirectory;
        if (!Directory.Exists(directory))
            return [];
        var canonical = HistorySummaryCache.CanonicalDirectoryKey(directory);
        var indexPath = HistorySummaryCache.IndexFilePath(paths, "jobs", canonical);
        var cache = GetOrCreateDirectoryCache(canonical, indexPath);
        lock (cache.Gate)
        {
            var nowTicks = DateTime.UtcNow.Ticks;
            var jobFiles = new List<(string Name, long Length, long Ticks)>();
            var progressFiles = new Dictionary<string, (long Length, long Ticks)>(StringComparer.OrdinalIgnoreCase);
            var ownerFiles = new Dictionary<string, (long Length, long Ticks)>(StringComparer.OrdinalIgnoreCase);
            var enumerable = new FileSystemEnumerable<(string Name, long Length, long Ticks)>(
                directory,
                static (ref entry) => (entry.FileName.ToString(), entry.Length, entry.LastWriteTimeUtc.Ticks))
            {
                ShouldIncludePredicate = static (ref entry) => !entry.IsDirectory
            };
            foreach (var item in enumerable)
            {
                var name = item.Name;
                if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    jobFiles.Add(item);
                else if (name.EndsWith(".progress", StringComparison.OrdinalIgnoreCase))
                    progressFiles[name[..^9]] = (item.Length, item.Ticks);
                else if (name.EndsWith(".json.owner", StringComparison.OrdinalIgnoreCase))
                    ownerFiles[name[..^11]] = (item.Length, item.Ticks);
            }

            if (cache.SettledSnapshot is { } settled
                && jobFiles.Count == cache.Entries.Count
                && OwnerFilesMatch(cache.SettledOwnerStamps, ownerFiles, nowTicks))
            {
                var allUnchanged = true;
                foreach (var (name, length, ticks) in jobFiles)
                {
                    var id = name[..^5];
                    var hasProgress = progressFiles.TryGetValue(id, out var progressStamp);
                    if (HistorySummaryCache.IsFreshOrFuture(ticks, nowTicks)
                        || (hasProgress && HistorySummaryCache.IsFreshOrFuture(progressStamp.Ticks, nowTicks))
                        || !cache.Entries.TryGetValue(name, out var cached)
                        || cached.Entry.Length != length
                        || cached.Entry.LastWriteUtcTicks != ticks
                        || cached.Entry.HasProgress != hasProgress
                        || (hasProgress && (cached.Entry.ProgressLength != progressStamp.Length || cached.Entry.ProgressLastWriteUtcTicks != progressStamp.Ticks)))
                    {
                        allUnchanged = false;
                        break;
                    }
                }

                if (allUnchanged)
                    return settled;
            }

            var misses = new List<int>();
            var seen = new HashSet<string>(jobFiles.Count, StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < jobFiles.Count; index++)
            {
                var (name, length, ticks) = jobFiles[index];
                seen.Add(name);
                var id = name[..^5];
                var hasProgress = progressFiles.TryGetValue(id, out var progressStamp);
                if (HistorySummaryCache.IsFreshOrFuture(ticks, nowTicks)
                    || (hasProgress && HistorySummaryCache.IsFreshOrFuture(progressStamp.Ticks, nowTicks))
                    || !cache.Entries.TryGetValue(name, out var cached)
                    || cached.Entry.Length != length
                    || cached.Entry.LastWriteUtcTicks != ticks
                    || cached.Entry.HasProgress != hasProgress
                    || (hasProgress && (cached.Entry.ProgressLength != progressStamp.Length || cached.Entry.ProgressLastWriteUtcTicks != progressStamp.Ticks)))
                {
                    misses.Add(index);
                }
            }

            var loaded = new (JobIndexEntry? Entry, JobStatus? Unreadable)[misses.Count];
            if (misses.Count >= 16)
            {
                Parallel.For(0, misses.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, missIndex =>
                {
                    var (name, length, ticks) = jobFiles[misses[missIndex]];
                    var hasProgress = progressFiles.TryGetValue(name[..^5], out var progressStamp);
                    loaded[missIndex] = TryReadSummaryEntry(directory, name, length, ticks, hasProgress, progressStamp.Length, progressStamp.Ticks);
                });
            }
            else
            {
                for (var missIndex = 0; missIndex < misses.Count; missIndex++)
                {
                    var (name, length, ticks) = jobFiles[misses[missIndex]];
                    var hasProgress = progressFiles.TryGetValue(name[..^5], out var progressStamp);
                    loaded[missIndex] = TryReadSummaryEntry(directory, name, length, ticks, hasProgress, progressStamp.Length, progressStamp.Ticks);
                }
            }

            var dirty = false;
            var allSettled = true;
            var unreadableByIndex = new Dictionary<int, JobStatus>();
            for (var missIndex = 0; missIndex < misses.Count; missIndex++)
            {
                var fileIndex = misses[missIndex];
                var name = jobFiles[fileIndex].Name;
                var (entry, unreadable) = loaded[missIndex];
                if (entry is not null)
                {
                    var slot = new CachedJobSummary(entry);
                    if (!cache.Entries.TryGetValue(name, out var previous) || previous.Entry != entry)
                        dirty = true;
                    cache.Entries[name] = slot;
                }
                else
                {
                    if (cache.Entries.Remove(name))
                        dirty = true;
                    unreadableByIndex[fileIndex] = unreadable!;
                    allSettled = false;
                }
            }

            var result = new List<JobStatus>(jobFiles.Count);
            for (var index = 0; index < jobFiles.Count; index++)
            {
                if (unreadableByIndex.TryGetValue(index, out var unreadable))
                {
                    result.Add(unreadable);
                    continue;
                }

                var name = jobFiles[index].Name;
                var id = name[..^5];
                var filePath = Path.Combine(directory, name);
                try
                {
                    var slot = cache.Entries[name];
                    var hasOwner = ownerFiles.TryGetValue(id, out var ownerStamp);
                    result.Add(ObserveSummary(filePath, id, slot, hasOwner, ownerStamp, nowTicks, ref dirty, ref allSettled, cache, name));
                }
                catch (Exception ex) when (IsUnreadable(ex))
                {
                    if (cache.Entries.Remove(name))
                        dirty = true;
                    allSettled = false;
                    result.Add(new() { Id = id, Status = "unreadable", Path = filePath, Error = ex.Message, ActivityUnknown = true });
                }
            }

            List<string>? removed = null;
            foreach (var key in cache.Entries.Keys)
            {
                if (!seen.Contains(key))
                    (removed ??= []).Add(key);
            }

            if (removed is not null)
            {
                foreach (var stale in removed)
                    cache.Entries.Remove(stale);
                dirty = true;
            }

            if (allSettled)
            {
                cache.SettledSnapshot = [.. result];
                cache.SettledOwnerStamps = ownerFiles;
            }
            else
            {
                cache.SettledSnapshot = null;
                cache.SettledOwnerStamps = null;
            }

            if (dirty)
            {
                var entries = new List<JobIndexEntry>(cache.Entries.Count);
                foreach (var slot in cache.Entries.Values)
                    entries.Add(slot.Entry);
                HistorySummaryCache.TryWriteIndex(indexPath, new JobIndexDocument(IndexSchemaVersion, entries), HistoryIndexJsonContext.Default.JobIndexDocument);
            }

            return cache.SettledSnapshot ?? (IReadOnlyList<JobStatus>)result;
        }
    }

    private static bool OwnerFilesMatch(
        Dictionary<string, (long Length, long Ticks)>? settledOwners,
        Dictionary<string, (long Length, long Ticks)> currentOwners,
        long nowTicks)
    {
        if (settledOwners is null || settledOwners.Count != currentOwners.Count)
            return false;
        foreach (var (id, stamp) in currentOwners)
        {
            if (HistorySummaryCache.IsFreshOrFuture(stamp.Ticks, nowTicks)
                || !settledOwners.TryGetValue(id, out var previous)
                || previous != stamp)
            {
                return false;
            }
        }

        return true;
    }

    private static (JobIndexEntry? Entry, JobStatus? Unreadable) TryReadSummaryEntry(
        string directory,
        string name,
        long length,
        long ticks,
        bool hasProgress,
        long progressLength,
        long progressTicks)
    {
        var id = name[..^5];
        var filePath = Path.Combine(directory, name);
        try
        {
            if (!Guid.TryParseExact(id, "N", out _))
                throw new ArgumentException("Invalid job identifier.");
            return (ReadSummaryEntry(filePath, name, length, ticks, hasProgress, progressLength, progressTicks), null);
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            return (null, new() { Id = id, Status = "unreadable", Path = filePath, Error = ex.Message, ActivityUnknown = true });
        }
    }

    private static JobDirectoryCache GetOrCreateDirectoryCache(string canonical, string indexPath)
    {
        if (SummaryCaches.TryGetValue(canonical, out var existing))
            return existing;
        if (SummaryCaches.Count >= MaximumCachedDirectories)
            SummaryCaches.Clear();
        return SummaryCaches.GetOrAdd(canonical, _ => LoadDirectoryCache(indexPath));
    }

    private static JobDirectoryCache LoadDirectoryCache(string indexPath)
    {
        var cache = new JobDirectoryCache();
        var document = HistorySummaryCache.TryReadIndex(indexPath, HistoryIndexJsonContext.Default.JobIndexDocument);
        if (document is { SchemaVersion: IndexSchemaVersion, Entries: not null })
        {
            foreach (var entry in document.Entries)
            {
                if (!string.IsNullOrEmpty(entry.FileName))
                    cache.Entries[entry.FileName] = new CachedJobSummary(entry);
            }
        }

        return cache;
    }

    private static JobStatus ObserveSummary(
        string filePath,
        string id,
        CachedJobSummary slot,
        bool hasOwner,
        (long Length, long Ticks) ownerStamp,
        long nowTicks,
        ref bool dirty,
        ref bool allSettled,
        JobDirectoryCache cache,
        string name,
        bool refreshOnExit = true)
    {
        var entry = slot.Entry;
        if (entry.Status is not ("running" or "queued"))
            return slot.Materialized ??= ToJobStatus(entry);

        if (entry.Status == "running")
        {
            if (!HasOwnerIdentity(entry.ProcessId, entry.ProcessStartUtc))
            {
                return slot.Materialized ??= ToJobStatus(entry) with
                {
                    ActivityUnknown = true,
                    OwnerWarning = "The running job has an incomplete process identity."
                };
            }

            if (slot.ConfirmedInterrupted)
                return slot.Materialized!;
            if (!HistorySummaryCache.IsProcessAlive(entry.ProcessId, entry.ProcessStartUtc))
            {
                if (refreshOnExit)
                    return RefreshAndObserveSummary(filePath, id, nowTicks, ref dirty, ref allSettled, cache, name);
                slot.ConfirmedInterrupted = true;
                return slot.Materialized = ToJobStatus(entry) with { Status = "interrupted" };
            }

            allSettled = false;
            return ToJobStatus(entry);
        }

        if (slot.ConfirmedInterrupted
            && slot.ConfirmedOwnerExists == hasOwner
            && (!hasOwner
                || (slot.ConfirmedOwnerLength == ownerStamp.Length
                    && slot.ConfirmedOwnerTicks == ownerStamp.Ticks
                    && !HistorySummaryCache.IsFreshOrFuture(ownerStamp.Ticks, nowTicks))))
        {
            return slot.Materialized!;
        }

        var ownerFile = filePath + ".owner";
        (bool Present, int? ProcessId, string? ProcessStartUtc) owner;
        try
        {
            owner = hasOwner ? ReadOwnerIdentity(ownerFile) : default;
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            allSettled = false;
            return ToJobStatus(entry) with { ActivityUnknown = true, OwnerWarning = ex.Message };
        }

        if (owner.Present && !HasOwnerIdentity(owner.ProcessId, owner.ProcessStartUtc))
        {
            allSettled = false;
            return ToJobStatus(entry) with { ActivityUnknown = true, OwnerWarning = "The dispatched job has an incomplete process identity." };
        }

        if ((!owner.Present || !HistorySummaryCache.IsProcessAlive(owner.ProcessId, owner.ProcessStartUtc))
            && DateTimeOffset.TryParse(entry.CreatedAt, out var created)
            && DateTimeOffset.UtcNow - created > TimeSpan.FromSeconds(30))
        {
            if (refreshOnExit)
                return RefreshAndObserveSummary(filePath, id, nowTicks, ref dirty, ref allSettled, cache, name);
            slot.ConfirmedInterrupted = true;
            slot.ConfirmedOwnerExists = hasOwner;
            slot.ConfirmedOwnerLength = ownerStamp.Length;
            slot.ConfirmedOwnerTicks = ownerStamp.Ticks;
            return slot.Materialized = ToJobStatus(entry) with
            {
                Status = "interrupted",
                CanResume = true,
                RecoveryStrategy = "restart-not-started"
            };
        }

        allSettled = false;
        return ToJobStatus(entry);
    }

    private static JobStatus RefreshAndObserveSummary(
        string filePath,
        string id,
        long nowTicks,
        ref bool dirty,
        ref bool allSettled,
        JobDirectoryCache cache,
        string name)
    {
        var fileInfo = new FileInfo(filePath);
        var progressInfo = new FileInfo(Path.ChangeExtension(filePath, ".progress"));
        var ownerInfo = new FileInfo(filePath + ".owner");
        var hasProgress = progressInfo.Exists;
        var hasOwner = ownerInfo.Exists;
        var refreshed = ReadSummaryEntry(
            filePath,
            name,
            fileInfo.Exists ? fileInfo.Length : 0,
            fileInfo.Exists ? fileInfo.LastWriteTimeUtc.Ticks : 0,
            hasProgress,
            hasProgress ? progressInfo.Length : 0,
            hasProgress ? progressInfo.LastWriteTimeUtc.Ticks : 0);
        var slot = new CachedJobSummary(refreshed);
        if (!cache.Entries.TryGetValue(name, out var previous) || previous.Entry != refreshed)
            dirty = true;
        cache.Entries[name] = slot;
        var ownerStamp = hasOwner ? (ownerInfo.Length, ownerInfo.LastWriteTimeUtc.Ticks) : default;
        return ObserveSummary(filePath, id, slot, hasOwner, ownerStamp, nowTicks, ref dirty, ref allSettled, cache, name, refreshOnExit: false);
    }

    private static JobIndexEntry ReadSummaryEntry(
        string filePath,
        string fileName,
        long length,
        long lastWriteUtcTicks,
        bool hasProgress,
        long progressLength,
        long progressLastWriteUtcTicks)
    {
        string? id = null;
        string? status = null;
        string? createdAt = null;
        string? finishedAt = null;
        string? error = null;
        bool? canResume = null;
        string? recoveryStrategy = null;
        int? processId = null;
        string? processStartUtc = null;
        bool? activityUnknown = null;
        string? ownerWarning = null;
        string? progressWarning = null;
        string? requestOperation = null;
        string? requestKind = null;
        string? requestInstanceId = null;
        string? requestReviewId = null;
        string? requestServerAddress = null;
        string? requestServer = null;
        var hasProgressData = false;
        string? progressStage = null;
        long? progressBytes = null;
        long? progressTotalBytes = null;
        int? progressCompletedFiles = null;
        int? progressTotalFiles = null;

        using (var document = JsonFiles.ReadDocument(filePath))
        {
            foreach (var property in document.RootElement.EnumerateObject())
            {
                var value = property.Value;
                switch (property.Name)
                {
                    case "id": id = HistorySummaryCache.OptionalString(value); break;
                    case "status": status = HistorySummaryCache.OptionalString(value); break;
                    case "createdAt": createdAt = HistorySummaryCache.OptionalString(value); break;
                    case "finishedAt": finishedAt = HistorySummaryCache.OptionalString(value); break;
                    case "error": error = HistorySummaryCache.OptionalString(value); break;
                    case "canResume": canResume = HistorySummaryCache.OptionalBool(value); break;
                    case "recoveryStrategy": recoveryStrategy = HistorySummaryCache.OptionalString(value); break;
                    case "processId": processId = HistorySummaryCache.OptionalInt32(value); break;
                    case "processStartUtc": processStartUtc = HistorySummaryCache.OptionalString(value); break;
                    case "activityUnknown": activityUnknown = HistorySummaryCache.OptionalBool(value); break;
                    case "ownerWarning": ownerWarning = HistorySummaryCache.OptionalString(value); break;
                    case "progressWarning": progressWarning = HistorySummaryCache.OptionalString(value); break;
                    case "request":
                        if (value.ValueKind == JsonValueKind.Object)
                        {
                            ReadRequestSummary(value, out requestOperation, out requestKind, out requestInstanceId, out requestReviewId, out requestServerAddress, out requestServer);
                        }

                        break;
                    case "progress":
                        if (value.ValueKind == JsonValueKind.Object)
                        {
                            hasProgressData = true;
                            ReadProgressSummary(value, out progressStage, out progressBytes, out progressTotalBytes, out progressCompletedFiles, out progressTotalFiles);
                        }

                        break;
                }
            }
        }

        if (hasProgress)
        {
            try
            {
                using var progressDocument = JsonFiles.ReadDocument(Path.ChangeExtension(filePath, ".progress"));
                hasProgressData = true;
                ReadProgressSummary(progressDocument.RootElement, out progressStage, out progressBytes, out progressTotalBytes, out progressCompletedFiles, out progressTotalFiles);
            }
            catch (Exception ex) when (IsUnreadable(ex))
            {
                progressWarning = ex.Message;
            }
        }

        return new(
            fileName,
            length,
            lastWriteUtcTicks,
            hasProgress,
            progressLength,
            progressLastWriteUtcTicks,
            id,
            status,
            createdAt,
            finishedAt,
            error,
            canResume,
            recoveryStrategy,
            processId,
            processStartUtc,
            activityUnknown,
            ownerWarning,
            progressWarning,
            requestOperation,
            requestKind,
            requestInstanceId,
            requestReviewId,
            requestServerAddress,
            requestServer,
            hasProgressData,
            progressStage,
            progressBytes,
            progressTotalBytes,
            progressCompletedFiles,
            progressTotalFiles);
    }

    private static void ReadRequestSummary(
        JsonElement request,
        out string? operation,
        out string? kind,
        out string? instanceId,
        out string? reviewId,
        out string? serverAddress,
        out string? server)
    {
        operation = null;
        kind = null;
        instanceId = null;
        reviewId = null;
        serverAddress = null;
        server = null;
        foreach (var property in request.EnumerateObject())
        {
            if (property.Name == "operation")
            {
                operation = HistorySummaryCache.OptionalString(property.Value);
            }
            else if (property.Name == "parameters" && property.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var parameter in property.Value.EnumerateObject())
                {
                    switch (parameter.Name)
                    {
                        case "kind": kind = HistorySummaryCache.OptionalScalarText(parameter.Value); break;
                        case "instanceId": instanceId = HistorySummaryCache.OptionalScalarText(parameter.Value); break;
                        case "reviewId": reviewId = HistorySummaryCache.OptionalScalarText(parameter.Value); break;
                        case "options":
                            if (parameter.Value.ValueKind == JsonValueKind.Object)
                            {
                                foreach (var option in parameter.Value.EnumerateObject())
                                {
                                    if (option.Name == "serverAddress")
                                        serverAddress = HistorySummaryCache.OptionalScalarText(option.Value);
                                    else if (option.Name == "server")
                                        server = HistorySummaryCache.OptionalScalarText(option.Value);
                                }
                            }

                            break;
                    }
                }
            }
        }
    }

    private static void ReadProgressSummary(
        JsonElement progress,
        out string? stage,
        out long? bytes,
        out long? totalBytes,
        out int? completedFiles,
        out int? totalFiles)
    {
        stage = null;
        bytes = null;
        totalBytes = null;
        completedFiles = null;
        totalFiles = null;
        foreach (var property in progress.EnumerateObject())
        {
            switch (property.Name)
            {
                case "stage": stage = HistorySummaryCache.OptionalString(property.Value); break;
                case "bytes": bytes = HistorySummaryCache.OptionalInt64(property.Value); break;
                case "totalBytes": totalBytes = HistorySummaryCache.OptionalInt64(property.Value); break;
                case "completedFiles": completedFiles = HistorySummaryCache.OptionalInt32(property.Value); break;
                case "totalFiles": totalFiles = HistorySummaryCache.OptionalInt32(property.Value); break;
            }
        }
    }

    private static JobStatus ToJobStatus(JobIndexEntry entry)
    {
        JobRequest? request = null;
        if (entry.RequestOperation is not null
            || entry.RequestKind is not null
            || entry.RequestInstanceId is not null
            || entry.RequestReviewId is not null
            || entry.RequestServerAddress is not null
            || entry.RequestServer is not null)
        {
            JsonObject? parameters = null;
            if (entry.RequestKind is not null
                || entry.RequestInstanceId is not null
                || entry.RequestReviewId is not null
                || entry.RequestServerAddress is not null
                || entry.RequestServer is not null)
            {
                parameters = [];
                if (entry.RequestKind is not null) parameters["kind"] = entry.RequestKind;
                if (entry.RequestInstanceId is not null) parameters["instanceId"] = entry.RequestInstanceId;
                if (entry.RequestReviewId is not null) parameters["reviewId"] = entry.RequestReviewId;
                if (entry.RequestServerAddress is not null || entry.RequestServer is not null)
                {
                    var options = new JsonObject();
                    if (entry.RequestServerAddress is not null) options["serverAddress"] = entry.RequestServerAddress;
                    if (entry.RequestServer is not null) options["server"] = entry.RequestServer;
                    parameters["options"] = options;
                }
            }

            request = new JobRequest { Operation = entry.RequestOperation, Parameters = parameters };
        }

        var progress = entry.HasProgressData
            ? new LauncherProgress
            {
                Stage = entry.ProgressStage,
                Bytes = entry.ProgressBytes,
                TotalBytes = entry.ProgressTotalBytes,
                CompletedFiles = entry.ProgressCompletedFiles,
                TotalFiles = entry.ProgressTotalFiles
            }
            : null;

        return new()
        {
            Id = entry.Id,
            Status = entry.Status,
            CreatedAt = entry.CreatedAt,
            FinishedAt = entry.FinishedAt,
            Error = entry.Error,
            CanResume = entry.CanResume,
            RecoveryStrategy = entry.RecoveryStrategy,
            ProcessId = entry.ProcessId,
            ProcessStartUtc = entry.ProcessStartUtc,
            ActivityUnknown = entry.ActivityUnknown,
            OwnerWarning = entry.OwnerWarning,
            ProgressWarning = entry.ProgressWarning,
            Request = request,
            Progress = progress
        };
    }

    private static (bool Present, int? ProcessId, string? ProcessStartUtc) ReadOwnerIdentity(string ownerFile)
    {
        if (!File.Exists(ownerFile))
            return default;
        using var ownerDocument = JsonFiles.ReadDocument(ownerFile);
        int? processId = null;
        string? processStartUtc = null;
        foreach (var property in ownerDocument.RootElement.EnumerateObject())
        {
            if (property.Name == "processId")
                processId = HistorySummaryCache.OptionalInt32(property.Value);
            else if (property.Name == "processStartUtc")
                processStartUtc = HistorySummaryCache.OptionalString(property.Value);
        }

        return (true, processId, processStartUtc);
    }

    private sealed class JobDirectoryCache
    {
        internal Lock Gate { get; } = new();
        internal Dictionary<string, CachedJobSummary> Entries { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal IReadOnlyList<JobStatus>? SettledSnapshot { get; set; }
        internal Dictionary<string, (long Length, long Ticks)>? SettledOwnerStamps { get; set; }
    }

    private sealed class CachedJobSummary(JobIndexEntry entry)
    {
        internal JobIndexEntry Entry { get; } = entry;
        internal JobStatus? Materialized { get; set; }
        internal bool ConfirmedInterrupted { get; set; }
        internal bool ConfirmedOwnerExists { get; set; }
        internal long ConfirmedOwnerLength { get; set; }
        internal long ConfirmedOwnerTicks { get; set; }
    }

    private JsonObject GetRecord(string id) => JsonSerializer.SerializeToNode(Get(id), ApplicationJsonContext.Job)!.AsObject();

    /// <summary>Persists a queued operation request and returns its initial lifecycle snapshot.</summary>
    public async Task<JobStatus> CreateAsync(JobDefinition definition, string? resumedFrom = null, string? clientRequestId = null, CancellationToken ct = default)
    {
        if (clientRequestId is not null && !Guid.TryParseExact(clientRequestId, "N", out _))
            throw new ArgumentException("A client request identity must be a 32-digit GUID.", nameof(clientRequestId));
        var id = clientRequestId ?? Guid.NewGuid().ToString("N");
        using var admission = clientRequestId is null ? null : await ResourceLease.AcquireAsync(FilePath(id) + ".admission", ct).ConfigureAwait(false);
        if (clientRequestId is not null && File.Exists(FilePath(id)))
        {
            var existing = Get(id);
            if (existing.ClientRequestId != clientRequestId
                || existing.Request?.Operation != definition.Operation
                || !JsonNode.DeepEquals(existing.Request?.Parameters, definition.Parameters))
            {
                throw new LauncherOperationException("JOB_REQUEST_IDENTITY_CONFLICT", "This request identity already belongs to a different durable job. Nothing was resubmitted.");
            }

            existing.AdditionalData.Remove("existingRequest");
            return existing with { ExistingRequest = true };
        }

        var resumable = definition.CanResume;
        var state = new JobStatus
        {
            Id = id,
            Status = "queued",
            CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
            Request = new JobRequest
            {
                Operation = definition.Operation,
                Parameters = (JsonObject)definition.Parameters.DeepClone()
            },
            ResumedFrom = resumedFrom,
            CanResume = resumable,
            ClientRequestId = clientRequestId,
            RecoveryStrategy = resumable ? "replay-verified-files" : "inspect-effects-before-repeating"
        };
        if (resumedFrom is null) state.AdditionalData["resumedFrom"] = JsonSerializer.SerializeToElement((string?)null, ApplicationJsonContext.Default.String);
        if (clientRequestId is null) state.AdditionalData["clientRequestId"] = JsonSerializer.SerializeToElement((string?)null, ApplicationJsonContext.Default.String);
        await JsonFiles.WriteAsync(FilePath(id), JsonSerializer.SerializeToNode(state, ApplicationJsonContext.Job)!, ct).ConfigureAwait(false);
        await new LauncherActivityLog(paths).WriteAsync(resumedFrom is null ? "task.queued" : "task.resumed", definition.Parameters["instanceId"]?.ToString(), id, cancellationToken: System.Threading.CancellationToken.None).ConfigureAwait(false);
        return state;
    }

    public Task MarkDispatchedAsync(string id, int processId, string startUtc) => JsonFiles.WriteAsync(FilePath(id) + ".owner", new JsonObject { ["processId"] = processId, ["processStartUtc"] = startUtc });

    /// <summary>Creates a fresh attempt for a resumable request; the host executes it through RunAsync.</summary>
    public async Task<JobStatus> ResumeAsync(string id, CancellationToken cancellationToken = default)
    {
        var state = Get(id);
        if (state.Status is "running" or "queued" or "succeeded")
            return state;
        if (state.CanResume != true)
            throw new LauncherOperationException("JOB_NOT_RESUMABLE", "Inspect the previous task effects before explicitly starting another operation.", JsonSerializer.SerializeToNode(state, ApplicationJsonContext.Job));
        return await CreateAsync(ReadDefinition(GetRecord(id)), id, ct: cancellationToken).ConfigureAwait(false);
    }

    private static JobDefinition ReadDefinition(JsonObject state)
    {
        if (state["request"] is not JsonObject request
            || request["operation"] is not JsonValue operation || !operation.TryGetValue<string>(out var name) || string.IsNullOrWhiteSpace(name)
            || request["parameters"] is not JsonObject parameters)
        {
            throw new InvalidDataException("The job must contain a request with an operation and parameters object.");
        }

        return new JobDefinition(name, (JsonObject)parameters.DeepClone(), state["canResume"]?.GetValue<bool>() == true);
    }

    /// <summary>Requests cooperative cancellation without changing a terminal task or claiming it has stopped.</summary>
    public async Task<JobStatus> CancelAsync(string id, CancellationToken ct = default)
    {
        var state = Get(id);
        if (state.Status is "succeeded" or "failed" or "canceled" or "interrupted")
            return state;
        await File.WriteAllTextAsync(FilePath(id) + ".cancel", DateTimeOffset.UtcNow.ToString("O"), ct).ConfigureAwait(false);
        state.AdditionalData.Remove("cancelRequested");
        await new LauncherActivityLog(paths).WriteAsync("task.cancel-requested", state.Request?.Parameters?["instanceId"]?.ToString(), id, cancellationToken: System.Threading.CancellationToken.None).ConfigureAwait(false);
        return state with { CancelRequested = true };
    }

    public async Task<JsonNode?> RunAsync(string id, Func<JobDefinition, CancellationToken, Task<JsonNode?>> execute, CancellationToken ct = default)
    {
        using var lease = await ResourceLease.AcquireAsync(resource: FilePath(id), cancellationToken: ct).ConfigureAwait(false);
        var state = GetRecord(id);
        if (state["status"]?.GetValue<string>() == "succeeded")
            return state["result"]?.DeepClone();
        var instanceId = (state["request"] as JsonObject)?["parameters"] is JsonObject parameters
            ? parameters["instanceId"]?.ToString() : null;
        state["status"] = "running";
        state["processId"] = Environment.ProcessId;
        using var owner = Process.GetCurrentProcess();
        state["processStartUtc"] = owner.StartTime.ToUniversalTime().ToString("O");
        await JsonFiles.WriteAsync(FilePath(id), state, ct).ConfigureAwait(false);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var watching = new CancellationTokenSource();
        var watcher = WatchCancellationAsync(FilePath(id) + ".cancel", linked, watching.Token);
        try
        {
            if (File.Exists(FilePath(id) + ".cancel"))
                linked.Cancel();
            linked.Token.ThrowIfCancellationRequested();
            var result = await execute(ReadDefinition(state), linked.Token).ConfigureAwait(false);
            state["status"] = "succeeded";
            state["result"] = result?.DeepClone();
            state["finishedAt"] = DateTimeOffset.UtcNow.ToString("O");
            if (!await new LauncherActivityLog(paths).WriteAsync("task.succeeded", instanceId, id, cancellationToken: System.Threading.CancellationToken.None).ConfigureAwait(false))
                state["activityLogWarning"] = "ACTIVITY_LOG_UNAVAILABLE";
            await JsonFiles.WriteAsync(FilePath(id), state, cancellationToken: System.Threading.CancellationToken.None).ConfigureAwait(false);
            return result;
        }
        catch (Exception ex)
        {
            state["status"] = ex is OperationCanceledException ? "canceled" : "failed";
            state["error"] = ex.Message;
            state["failure"] = LauncherOperationException.ToResult(ex);
            state["finishedAt"] = DateTimeOffset.UtcNow.ToString("O");
            if (!await new LauncherActivityLog(paths).WriteAsync(ex is OperationCanceledException ? "task.canceled" : "task.failed", instanceId, id,
                code: state["failure"]?["error"]?["code"]?.ToString(), nativeError: ex.HResult, httpStatus: state["failure"]?["error"]?["httpStatus"]?.GetValue<int>(), cancellationToken: System.Threading.CancellationToken.None).ConfigureAwait(false))
            {
                state["activityLogWarning"] = "ACTIVITY_LOG_UNAVAILABLE";
            }

            await JsonFiles.WriteAsync(FilePath(id), state, cancellationToken: System.Threading.CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        finally
        {
            watching.Cancel();
            await watcher.ConfigureAwait(false);
        }
    }

    private static async Task WatchCancellationAsync(string marker, CancellationTokenSource operation, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                if (File.Exists(marker))
                {
                    operation.Cancel();
                    return;
                }

                await Task.Delay(100, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
    }

    private static bool HasOwnerIdentity(int? processId, string? processStartUtc) =>
        processId is > 0 && !string.IsNullOrEmpty(processStartUtc) && DateTimeOffset.TryParse(processStartUtc, out _);
}