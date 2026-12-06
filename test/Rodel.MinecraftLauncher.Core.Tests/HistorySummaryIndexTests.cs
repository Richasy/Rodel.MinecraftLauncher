// Copyright (c) Richasy. All rights reserved.

using Rodel.MinecraftLauncher.Core.Application;
using Rodel.MinecraftLauncher.Core.Launch;
using Rodel.MinecraftLauncher.Core.Storage;
using Rodel.MinecraftLauncher.Core.Tests.Infrastructure;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Rodel.MinecraftLauncher.Core.Tests;

/// <summary>Protects persistent summary indexing and invalidation for session and task observations.</summary>
[TestClass]
public sealed class HistorySummaryIndexTests
{
    /// <summary>
    /// Author review: summary indexing reads aged history from a disposable cache file instead of reopening
    /// every record. Existing SessionActivityTests and SessionDiagnosticTests only cover full List/Get reads.
    /// This case protects external additions, same-length rapid overwrites, deletions, unreadable sidecars,
    /// dead-vs-live running records, and transparent fallback when the index file itself is corrupted on disk.
    /// </summary>
    [TestMethod]
    public async Task SessionSummaries_DetectsDiskChangesCorruptIndexAndStaleRunningRecords() => await ReportStorage.RunAsync(async paths =>
    {
        var ct = TestContext.CancellationToken;
        paths.EnsureDirectories();
        var service = new SessionService(paths);

        // Seed a corrupt index file before the directory is ever loaded into memory to verify cold fallback.
        var indexDir = Path.Combine(paths.CacheDirectory, "history-index");
        Directory.CreateDirectory(indexDir);
        var canonicalSessions = ResourceLease.CanonicalPath(paths.SessionsDirectory).TrimEnd('\\', '/').ToUpperInvariant();
        var sessionsHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalSessions)))[..16];
        var indexFile = Path.Combine(indexDir, $"sessions-{sessionsHash}.json");
        await File.WriteAllTextAsync(indexFile, "{not-valid-json", ct);

        using var currentProcess = Process.GetCurrentProcess();
        var currentStart = currentProcess.StartTime.ToUniversalTime().ToString("O");
        var exitedId = Guid.NewGuid().ToString("N");
        var staleId = Guid.NewGuid().ToString("N");
        var liveId = Guid.NewGuid().ToString("N");
        var brokenId = Guid.NewGuid().ToString("N");

        var exitedFile = Path.Combine(paths.SessionsDirectory, exitedId + ".json");
        var staleFile = Path.Combine(paths.SessionsDirectory, staleId + ".json");
        var liveFile = Path.Combine(paths.SessionsDirectory, liveId + ".json");
        var brokenFile = Path.Combine(paths.SessionsDirectory, brokenId + ".json");

        var exitedRecord = new JsonObject
        {
            ["id"] = exitedId,
            ["instanceId"] = "inst-1",
            ["versionId"] = "1.21.1",
            ["status"] = "exited",
            ["exitCode"] = 0,
            ["createdAt"] = "2026-01-01T00:00:00.0000000+00:00",
            ["exitedAt"] = "2026-01-01T00:01:00.0000000+00:00",
            ["gameDirectory"] = Path.Combine(paths.Root, "game-exited"),
            ["arguments"] = new JsonArray("--large-argument-payload-not-indexed")
        };
        await File.WriteAllTextAsync(exitedFile, exitedRecord.ToJsonString(), ct);
        File.SetLastWriteTimeUtc(exitedFile, DateTime.UtcNow.AddMinutes(-10));

        // A non-existent start timestamp with a high PID simulates a permanently dead running record.
        var staleRecord = new JsonObject
        {
            ["id"] = staleId,
            ["instanceId"] = "inst-1",
            ["status"] = "running",
            ["createdAt"] = "2026-01-01T00:00:00.0000000+00:00",
            ["processId"] = 999999,
            ["processStartUtc"] = "2020-01-01T00:00:00.0000000Z",
            ["monitorId"] = 999998,
            ["monitorStartUtc"] = "2020-01-01T00:00:00.0000000Z",
            ["gameDirectory"] = Path.Combine(paths.Root, "game-stale")
        };
        await File.WriteAllTextAsync(staleFile, staleRecord.ToJsonString(), ct);
        File.SetLastWriteTimeUtc(staleFile, DateTime.UtcNow.AddMinutes(-10));

        var liveRecord = new JsonObject
        {
            ["id"] = liveId,
            ["instanceId"] = "inst-2",
            ["status"] = "running",
            ["createdAt"] = currentStart,
            ["processId"] = currentProcess.Id,
            ["processStartUtc"] = currentStart,
            ["gameDirectory"] = Path.Combine(paths.Root, "game-live")
        };
        await File.WriteAllTextAsync(liveFile, liveRecord.ToJsonString(), ct);
        File.SetLastWriteTimeUtc(liveFile, DateTime.UtcNow.AddMinutes(-10));

        await File.WriteAllTextAsync(brokenFile, "{corrupt", ct);
        await JsonFiles.WriteAsync(brokenFile + ".activity", new JsonObject
        {
            ["status"] = "running",
            ["gameDirectory"] = Path.Combine(paths.Root, "game-broken"),
            ["processId"] = currentProcess.Id,
            ["processStartUtc"] = currentStart
        }, ct);

        var first = service.ListSummaries().ToDictionary(item => item.Id!, StringComparer.Ordinal);
        Assert.HasCount(4, first);
        Assert.AreEqual("exited", first[exitedId].Status);
        Assert.AreEqual(0, first[exitedId].ExitCode);
        Assert.AreEqual("interrupted", first[staleId].Status);
        Assert.AreEqual("process_gone", first[staleId].Readiness);
        Assert.AreEqual("running", first[liveId].Status);
        Assert.AreEqual("unreadable", first[brokenId].Status);
        Assert.IsNotNull(first[brokenId].Activity);
        Assert.IsTrue(SessionService.HasActiveGame(Path.Combine(paths.Root, "game-live"), [.. first.Values]));
        Assert.IsTrue(SessionService.HasActiveGame(Path.Combine(paths.Root, "game-broken"), [.. first.Values]));
        Assert.IsFalse(SessionService.HasActiveGame(Path.Combine(paths.Root, "game-stale"), [.. first.Values]));

        // Verify the corrupt persistent index was transparently recovered and replaced with valid JSON.
        Assert.IsTrue(File.Exists(indexFile));
        var repairedIndex = JsonFiles.ReadObject(indexFile);
        Assert.AreEqual(1, repairedIndex["schemaVersion"]?.GetValue<int>());

        // Second read exercises the aged index-hit path and dead-PID memoization.
        var cached = service.ListSummaries().ToDictionary(item => item.Id!, StringComparer.Ordinal);
        Assert.AreEqual("interrupted", cached[staleId].Status);
        Assert.AreEqual("running", cached[liveId].Status);

        // Overwrite with an exact-same-length payload twice inside the freshness window; both updates must appear immediately.
        exitedRecord["exitCode"] = 1;
        await File.WriteAllTextAsync(exitedFile, exitedRecord.ToJsonString(), ct);
        Assert.AreEqual(1, service.ListSummaries().Single(item => item.Id == exitedId).ExitCode);
        exitedRecord["exitCode"] = 2;
        await File.WriteAllTextAsync(exitedFile, exitedRecord.ToJsonString(), ct);
        Assert.AreEqual(2, service.ListSummaries().Single(item => item.Id == exitedId).ExitCode);

        // Transition the previously stale running record on disk to exited; cached interrupted state must not mask it.
        staleRecord["status"] = "exited";
        staleRecord["exitCode"] = 0;
        await File.WriteAllTextAsync(staleFile, staleRecord.ToJsonString(), ct);
        var afterTransition = service.ListSummaries().Single(item => item.Id == staleId);
        Assert.AreEqual("exited", afterTransition.Status);
        Assert.AreEqual(0, afterTransition.ExitCode);

        // Deleting a record must remove it from summaries immediately.
        File.Delete(liveFile);
        var afterDelete = service.ListSummaries();
        Assert.HasCount(3, afterDelete);
        Assert.IsFalse(afterDelete.Any(item => item.Id == liveId));
    });

    /// <summary>
    /// Author review: task summaries must retain request routing fields and track .progress and .json.owner
    /// sidecar changes even when the main aged task JSON is unchanged. JobReadTests only covers Get/RunAsync.
    /// </summary>
    [TestMethod]
    public async Task JobSummaries_TracksProgressAndOwnerSidecarsAndDetectsChanges() => await ReportStorage.RunAsync(async paths =>
    {
        var ct = TestContext.CancellationToken;
        paths.EnsureDirectories();
        var jobs = new JobService(paths);

        using var currentProcess = Process.GetCurrentProcess();
        var currentStart = currentProcess.StartTime.ToUniversalTime().ToString("O");
        var launchJobId = Guid.NewGuid().ToString("N");
        var staleRunningId = Guid.NewGuid().ToString("N");
        var queuedJobId = Guid.NewGuid().ToString("N");

        var launchFile = Path.Combine(paths.JobsDirectory, launchJobId + ".json");
        var progressFile = Path.ChangeExtension(launchFile, ".progress");
        var staleRunningFile = Path.Combine(paths.JobsDirectory, staleRunningId + ".json");
        var queuedFile = Path.Combine(paths.JobsDirectory, queuedJobId + ".json");
        var ownerFile = queuedFile + ".owner";

        await File.WriteAllTextAsync(launchFile, new JsonObject
        {
            ["id"] = launchJobId,
            ["status"] = "succeeded",
            ["createdAt"] = "2026-01-01T00:00:00Z",
            ["finishedAt"] = "2026-01-01T00:01:00Z",
            ["request"] = new JsonObject
            {
                ["operation"] = "launcher-task",
                ["parameters"] = new JsonObject
                {
                    ["kind"] = "launch",
                    ["instanceId"] = "inst-1",
                    ["options"] = new JsonObject { ["serverAddress"] = "play.example.org" }
                }
            },
            ["result"] = new JsonObject { ["largePayload"] = "not-required-for-summary" }
        }.ToJsonString(), ct);
        File.SetLastWriteTimeUtc(launchFile, DateTime.UtcNow.AddMinutes(-10));

        await File.WriteAllTextAsync(staleRunningFile, new JsonObject
        {
            ["id"] = staleRunningId,
            ["status"] = "running",
            ["createdAt"] = "2026-01-01T00:00:00Z",
            ["processId"] = 999999,
            ["processStartUtc"] = "2020-01-01T00:00:00.0000000Z",
            ["request"] = new JsonObject
            {
                ["operation"] = "launcher-task",
                ["parameters"] = new JsonObject { ["kind"] = "install-instance", ["instanceId"] = "inst-1" }
            }
        }.ToJsonString(), ct);
        File.SetLastWriteTimeUtc(staleRunningFile, DateTime.UtcNow.AddMinutes(-10));

        await File.WriteAllTextAsync(queuedFile, new JsonObject
        {
            ["id"] = queuedJobId,
            ["status"] = "queued",
            ["createdAt"] = "2026-01-01T00:00:00Z",
            ["request"] = new JsonObject
            {
                ["operation"] = "launcher-task",
                ["parameters"] = new JsonObject { ["kind"] = "apply-content-review", ["instanceId"] = "inst-2", ["reviewId"] = "rev-42" }
            }
        }.ToJsonString(), ct);
        File.SetLastWriteTimeUtc(queuedFile, DateTime.UtcNow.AddMinutes(-10));
        await File.WriteAllTextAsync(ownerFile, new JsonObject
        {
            ["processId"] = currentProcess.Id,
            ["processStartUtc"] = currentStart
        }.ToJsonString(), ct);
        File.SetLastWriteTimeUtc(ownerFile, DateTime.UtcNow.AddMinutes(-10));

        var first = jobs.ListSummaries().ToDictionary(item => item.Id!, StringComparer.Ordinal);
        Assert.HasCount(3, first);
        Assert.AreEqual("launcher-task", first[launchJobId].Request?.Operation);
        Assert.AreEqual("launch", first[launchJobId].Request?.Parameters?["kind"]?.ToString());
        Assert.AreEqual("inst-1", first[launchJobId].Request?.Parameters?["instanceId"]?.ToString());
        Assert.AreEqual("play.example.org", first[launchJobId].Request?.Parameters?["options"]?["serverAddress"]?.ToString());
        Assert.IsNull(first[launchJobId].Progress);
        Assert.AreEqual("interrupted", first[staleRunningId].Status);
        Assert.AreEqual("queued", first[queuedJobId].Status);
        Assert.AreEqual("rev-42", first[queuedJobId].Request?.Parameters?["reviewId"]?.ToString());

        // Adding and updating a .progress sidecar while the main .json file stays aged/unchanged must appear immediately.
        await File.WriteAllTextAsync(progressFile, new JsonObject { ["stage"] = "download", ["bytes"] = 50, ["totalBytes"] = 100 }.ToJsonString(), ct);
        var withProgress = jobs.ListSummaries().Single(item => item.Id == launchJobId);
        Assert.AreEqual("download", withProgress.Progress?.Stage);
        Assert.AreEqual(50L, withProgress.Progress?.Bytes);
        Assert.AreEqual(100L, withProgress.Progress?.TotalBytes);

        await File.WriteAllTextAsync(progressFile, "{broken-progress", ct);
        var brokenProgress = jobs.ListSummaries().Single(item => item.Id == launchJobId);
        Assert.IsFalse(string.IsNullOrEmpty(brokenProgress.ProgressWarning));

        // Replacing the live owner sidecar with a dead PID must transition the old queued job to interrupted.
        await File.WriteAllTextAsync(ownerFile, new JsonObject
        {
            ["processId"] = 999999,
            ["processStartUtc"] = "2020-01-01T00:00:00.0000000Z"
        }.ToJsonString(), ct);
        var interruptedQueued = jobs.ListSummaries().Single(item => item.Id == queuedJobId);
        Assert.AreEqual("interrupted", interruptedQueued.Status);
        Assert.IsTrue(interruptedQueued.CanResume);
        Assert.AreEqual("restart-not-started", interruptedQueued.RecoveryStrategy);

        // Corrupting the owner sidecar must override a previously confirmed-interrupted queued summary.
        await File.WriteAllTextAsync(ownerFile, "{broken-owner", ct);
        var unknownQueued = jobs.ListSummaries().Single(item => item.Id == queuedJobId);
        Assert.IsTrue(unknownQueued.ActivityUnknown);
        Assert.IsFalse(string.IsNullOrEmpty(unknownQueued.OwnerWarning));
    });

    /// <summary>Gets or sets cancellation for isolated history storage tests.</summary>
    public TestContext TestContext { get; set; } = null!;
}