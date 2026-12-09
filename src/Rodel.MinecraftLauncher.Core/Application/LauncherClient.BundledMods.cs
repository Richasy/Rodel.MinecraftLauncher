// Copyright (c) Richasy. All rights reserved.

using Rodel.MinecraftLauncher.Core.Content;
using Rodel.MinecraftLauncher.Core.Downloads;
using Rodel.MinecraftLauncher.Core.Storage;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Rodel.MinecraftLauncher.Core.Application;

public sealed partial class LauncherClient
{
    /// <summary>Reads the online open-source catalog (with ETag cache) and actual installed state without modifying instance files.</summary>
    public Task<BundledModCatalog> GetBundledModsAsync(string instanceId, CancellationToken ct = default)
        => GetBundledModsAsync(instanceId, null, ct, forceRefresh: false);

    /// <summary>Reads the open-source catalog using an optional mods display snapshot and optional forced ETag refresh.</summary>
    public async Task<BundledModCatalog> GetBundledModsAsync(
        string instanceId,
        IReadOnlyList<ContentEntry>? inventory,
        CancellationToken ct = default,
        bool forceRefresh = false)
    {
        var context = await GetContentContextAsync(instanceId, ct: ct).ConfigureAwait(false);
        var (document, fromCache) = await OpenModCatalogClient.FetchAsync(paths, forceRefresh, ct).ConfigureAwait(false);
        var resolved = OpenModCatalogClient.ResolvePackages(document, context);
        var game = Instances.Get(instanceId).GameDirectory;

        var modsInventory = (inventory ?? await Content.ListAsync(game, "mods", ct: ct).ConfigureAwait(false)).ToArray();
        var catalogModIds = resolved.Where(p => p.Kind == "mods").Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < modsInventory.Length; i++)
        {
            var entry = modsInventory[i];
            if (entry.Sha1 is null && ModId(entry) is { } id && catalogModIds.Contains(id))
                modsInventory[i] = await ContentService.InspectListedModAsync(game, entry.FileName, ct).ConfigureAwait(false);
        }

        var resourcePacksInventory = resolved.Any(p => p.Kind == "resourcepacks")
            ? (await Content.ListAsync(game, "resourcepacks", ct: ct).ConfigureAwait(false)).ToArray()
            : [];
        for (var i = 0; i < resourcePacksInventory.Length; i++)
        {
            var entry = resourcePacksInventory[i];
            if (entry.Sha1 is null && !entry.Directory)
            {
                var fullPath = Path.Combine(game, entry.Path);
                if (File.Exists(fullPath))
                {
                    var digests = await FileIntegrity.ReadAsync(fullPath, sha1: true, sha256: false, sha512: false, ct).ConfigureAwait(false);
                    entry.Sha1 = digests.Sha1;
                    entry.Size = digests.Size;
                }
            }
        }

        var byId = resolved.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var visiblePackages = resolved.Where(p => p.Visible).ToArray();

        return new BundledModCatalog
        {
            InstanceId = instanceId,
            Context = context,
            Incompatibility = OpenModCatalogClient.ComputeIncompatibility(document, context, resolved),
            MinecraftVersions = OpenModCatalogClient.CollectMinecraftVersions(document, context.Loader),
            RuntimeTargets = OpenModCatalogClient.CollectRuntimeTargets(document),
            ReleaseTag = document.ReleaseTag,
            FromCache = fromCache,
            Mods = [.. visiblePackages.Select(package =>
            {
                var installedMatches = FindInstalledMatches(package, modsInventory, resourcePacksInventory);
                var installedExact = installedMatches.Length == 1
                    && installedMatches[0].Enabled
                    && string.Equals(installedMatches[0].Sha1, package.Sha1, StringComparison.OrdinalIgnoreCase);
                var installedVersion = installedMatches.Length > 0 ? ExtractInstalledVersion(installedMatches[0], package.Kind) : null;
                var updateAvailable = installedMatches.Length > 0 && !installedExact;
                var closure = CollectDependencies(package.Id, byId);
                var visibleRequires = closure.Where(dep => dep.Visible).Select(dep => dep.Id).ToArray();
                var dependencySummaries = closure.Select(dep =>
                {
                    var depMatches = FindInstalledMatches(dep, modsInventory, resourcePacksInventory);
                    var depInstalled = dep.Kind == "mods" && IsReusableSharedDependency(dep, depMatches, context.MinecraftVersion!, [package]);
                    return new BundledModDependency
                    {
                        Id = dep.Id,
                        Name = dep.Name,
                        Version = dep.Version,
                        Installed = depInstalled,
                    };
                }).ToArray();

                return new BundledMod
                {
                    Id = package.Id,
                    Kind = package.Kind,
                    Name = package.Name,
                    Description = package.Entry.Summary,
                    DescriptionZh = package.Entry.SummaryZh ?? package.Entry.Summary,
                    Version = package.Version,
                    MinecraftVersion = package.MinecraftVersion,
                    Loader = package.Loader,
                    Source = package.Entry.Source,
                    IconUrl = package.Entry.IconUrl,
                    Homepage = package.Entry.Homepage,
                    License = package.Entry.License,
                    FileName = package.FileName,
                    Size = package.Size,
                    InstalledVersion = installedVersion,
                    Installed = installedExact,
                    UpdateAvailable = updateAvailable,
                    Requires = visibleRequires,
                    Dependencies = dependencySummaries,
                };
            })],
        };
    }

    /// <summary>Freezes selected open-source catalog items, their required dependency closure, and current inventory before installation.</summary>
    public async Task<ContentReview> ReviewBundledModsAsync(string instanceId, IReadOnlyList<string> modIds, CancellationToken ct = default)
    {
        EnsureInstanceIdle(instanceId);
        var context = await GetContentContextAsync(instanceId, ct: ct).ConfigureAwait(false);
        var (document, _) = await OpenModCatalogClient.FetchAsync(paths, forceRefresh: false, ct).ConfigureAwait(false);
        var resolved = OpenModCatalogClient.ResolvePackages(document, context);
        if (OpenModCatalogClient.ComputeIncompatibility(document, context, resolved) is { } reason)
            throw new LauncherOperationException("BUNDLED_MOD_INCOMPATIBLE", "No open-source catalog packages match this runtime.", new JsonObject { ["reason"] = reason });

        var byId = resolved.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var selected = modIds.Distinct(StringComparer.Ordinal).ToArray();
        if (selected.Length == 0 || selected.Any(id => !byId.TryGetValue(id, out var pkg) || !pkg.Visible))
            throw new ArgumentException("Select one or more compatible catalog items.", nameof(modIds));

        var game = Instances.Get(instanceId).GameDirectory;
        var fingerprint = await ContentInventoryFingerprintAsync(instanceId, ct).ConfigureAwait(false);

        var ordered = new List<ResolvedCatalogPackage>();
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        void Include(string id)
        {
            if (!visited.Add(id))
                return;
            if (!visiting.Add(id))
                throw new InvalidDataException($"Circular dependency detected in catalog for '{id}'.");
            if (!byId.TryGetValue(id, out var package))
                throw new LauncherOperationException("BUNDLED_MOD_INCOMPATIBLE", $"Required dependency '{id}' is not available for {context.MinecraftVersion} / {context.Loader}.");
            foreach (var req in package.Artifact.Requires)
                Include(req.Id);
            visiting.Remove(id);
            ordered.Add(package);
        }

        foreach (var id in selected)
            Include(id);

        var modsInventory = await Content.ListAsync(game, "mods", ct: ct).ConfigureAwait(false);
        var minecraftVersion = context.MinecraftVersion!;

        bool KeepDependency(ResolvedCatalogPackage package)
        {
            if (selected.Contains(package.Id) || package.Visible || package.Kind != "mods")
                return false;
            var existing = modsInventory.Where(entry => ModId(entry) == package.Id).ToArray();
            return IsReusableSharedDependency(package, existing, minecraftVersion, ordered);
        }

        var nodes = ordered.Where(package => !KeepDependency(package)).Select(package => new ContentPlanNode
        {
            Platform = "rodel-catalog",
            ProjectId = package.Id,
            VersionId = package.Version,
            FileName = package.FileName,
            Kind = package.Kind,
            DownloadUrl = package.DownloadUrl,
            Sha1 = package.Sha1,
            Sha256 = package.Sha256,
            Size = package.Size,
            GameVersion = package.MinecraftVersion,
            Loader = package.Kind == "resourcepacks" ? "vanilla" : package.Loader,
            Dependency = !selected.Contains(package.Id),
            DesiredEnabled = true,
            Title = package.Name,
            IconUrl = package.Entry.IconUrl,
            Dependencies = package.BuildDependenciesObject(),
            Upstream = package.BuildMetadataObject(),
        }).ToArray();

        var plan = new ContentInstallPlan
        {
            Platform = "rodel-catalog",
            PrimaryProject = selected[0],
            PrimaryProjects = selected,
            GameDirectory = game,
            LockFingerprint = await ContentService.LockFingerprintAsync(game, ct).ConfigureAwait(false),
            Nodes = nodes,
            Edges = [],
            Conflicts = [],
            Warnings = [],
            CanApply = true,
        };
        var review = new ContentReview
        {
            Id = Guid.NewGuid().ToString("N"),
            InstanceId = instanceId,
            Mode = "builtin",
            GameDirectory = game,
            Context = context,
            Fingerprint = fingerprint,
            Plan = plan,
            CanApply = true,
        };
        await JsonFiles.WriteAsync(ContentReviewPath(review.Id), JsonSerializer.SerializeToNode(review, ContentJsonContext.Review)!, ct).ConfigureAwait(false);
        return review;
    }

    private async Task<ContentInstallReceipt> ApplyBundledModsAsync(ContentReview review, CancellationToken ct)
    {
        var plan = review.Plan ?? throw new InvalidDataException("The catalog selection is missing.");
        var actual = await GetContentContextAsync(review.InstanceId, ct: ct).ConfigureAwait(false);
        if (actual.MinecraftVersion != review.Context.MinecraftVersion || actual.Loader != review.Context.Loader)
            throw new LauncherOperationException("CONTENT_SOURCE_CHANGED", "The instance runtime changed; reopen the catalog selection.");

        var cacheRoot = Path.Combine(paths.CacheDirectory, "rodel-catalog", "files");
        Directory.CreateDirectory(cacheRoot);
        var httpClient = NetworkSettings.Client(paths, NetworkSettings.IdleTimeout(paths));
        var downloader = new DownloadService(paths, httpClient);

        var totalBytes = plan.Nodes.Sum(node => node.Size ?? 0L);
        long completedBytes = 0;
        var hydrated = new List<ContentPlanNode>(plan.Nodes.Count);
        var allowLocalFileDownload = OpenModCatalogClient.TryResolveLocalPath(OpenModCatalogClient.ResolveSource(paths), out _);

        foreach (var node in plan.Nodes)
        {
            ct.ThrowIfCancellationRequested();
            if (node.Platform != "rodel-catalog" || node.Kind is not ("mods" or "resourcepacks")
                || string.IsNullOrWhiteSpace(node.DownloadUrl)
                || string.IsNullOrWhiteSpace(node.Sha1)
                || string.IsNullOrWhiteSpace(node.Sha256)
                || node.Size is not > 0)
            {
                throw new LauncherOperationException("CONTENT_SOURCE_CHANGED", "The reviewed catalog entry is invalid; reopen the catalog selection.");
            }

            var ext = Path.GetExtension(node.FileName);
            if (string.IsNullOrWhiteSpace(ext))
                ext = node.Kind == "resourcepacks" ? ".zip" : ".jar";
            var cachedFile = Path.Combine(cacheRoot, node.Sha256.ToLowerInvariant() + ext);
            var downloadUri = new Uri(node.DownloadUrl, UriKind.Absolute);
            var baseOffset = completedBytes;
            var nodeProgress = new Progress<DownloadProgress>(p =>
            {
                var aggregateBytes = baseOffset + p.Bytes;
                var overall = totalBytes > 0 ? Math.Clamp(aggregateBytes * 100d / totalBytes, 0d, 100d) : (double?)null;
                DownloadEvents.Report(p with { Bytes = aggregateBytes, TotalBytes = totalBytes > 0 ? totalBytes : p.TotalBytes, Stage = "download", OverallPercent = overall });
            });

            if (downloadUri.IsFile)
            {
                if (!allowLocalFileDownload)
                    throw new InvalidDataException("Local file download URLs are only permitted when using a local catalog source.");
                await CopyAndVerifyLocalArtifactAsync(downloadUri.LocalPath, cachedFile, node.Sha1, node.Sha256, node.Size.Value, ct).ConfigureAwait(false);
                DownloadEvents.Report(new(cachedFile, baseOffset + node.Size.Value, totalBytes > 0 ? totalBytes : node.Size.Value, true, downloadUri.ToString())
                {
                    Stage = "download",
                    OverallPercent = totalBytes > 0 ? Math.Clamp((baseOffset + node.Size.Value) * 100d / totalBytes, 0d, 100d) : 100d,
                });
            }
            else
            {
                await downloader.DownloadAsync(
                    uri: downloadUri,
                    destination: cachedFile,
                    sha1: node.Sha1,
                    size: node.Size,
                    progress: nodeProgress,
                    sha256: node.Sha256,
                    cancellationToken: ct).ConfigureAwait(false);
            }

            // Verify the downloaded archive contains the expected mod identity / valid package structure.
            if (node.Kind == "mods")
            {
                var inspected = await ContentService.InspectPackageAsync(cachedFile, ct).ConfigureAwait(false);
                var actualId = ModId(inspected);
                if (!string.Equals(actualId, node.ProjectId, StringComparison.Ordinal))
                    throw new InvalidDataException($"Downloaded archive '{node.FileName}' declared mod ID '{actualId}', expected '{node.ProjectId}'.");
            }
            else
            {
                await ContentService.InspectSourceAsync("resourcepacks", cachedFile, ct).ConfigureAwait(false);
            }

            completedBytes += node.Size.Value;
            hydrated.Add(node with { Source = cachedFile, DesiredEnabled = true });
        }

        var localReplacements = new List<ContentEntry>();
        if (hydrated.Any(n => n.Kind == "mods"))
            localReplacements.AddRange(await Content.ListAsync(review.GameDirectory, "mods", ct: ct).ConfigureAwait(false));
        if (hydrated.Any(n => n.Kind == "resourcepacks"))
            localReplacements.AddRange(await Content.ListAsync(review.GameDirectory, "resourcepacks", ct: ct).ConfigureAwait(false));

        return await Content.ApplyGroupAsync(review.GameDirectory, hydrated, plan.LockFingerprint, plan.PrimaryProject, ct, localReplacements).ConfigureAwait(false);
    }

    private static async Task CopyAndVerifyLocalArtifactAsync(string sourcePath, string destinationPath, string sha1, string sha256, long size, CancellationToken ct)
    {
        if (File.Exists(destinationPath))
        {
            var existing = await FileIntegrity.ReadAsync(destinationPath, sha1: true, sha256: true, sha512: false, ct).ConfigureAwait(false);
            if (existing.Size == size
                && string.Equals(existing.Sha1, sha1, StringComparison.OrdinalIgnoreCase)
                && string.Equals(existing.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        var temp = destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(sourcePath, temp, overwrite: true);
            var digests = await FileIntegrity.ReadAsync(temp, sha1: true, sha256: true, sha512: false, ct).ConfigureAwait(false);
            if (digests.Size != size
                || !string.Equals(digests.Sha1, sha1, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(digests.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Artifact checksum mismatch for {sourcePath}.");
            }

            File.Move(temp, destinationPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(temp))
                File.Delete(temp);
            throw;
        }
    }

    private static ContentEntry[] FindInstalledMatches(
        ResolvedCatalogPackage package,
        IReadOnlyList<ContentEntry> modsInventory,
        IReadOnlyList<ContentEntry> resourcePacksInventory)
    {
        if (package.Kind == "mods")
        {
            return modsInventory.Where(entry =>
                string.Equals(ModId(entry), package.Id, StringComparison.Ordinal)
                || (IsCatalogPlatform(entry.Tracking?["platform"]?.ToString())
                    && string.Equals(entry.Tracking?["projectId"]?.ToString(), package.Id, StringComparison.Ordinal))).ToArray();
        }

        return resourcePacksInventory.Where(entry =>
            !entry.Directory && (
                (IsCatalogPlatform(entry.Tracking?["platform"]?.ToString())
                    && string.Equals(entry.Tracking?["projectId"]?.ToString(), package.Id, StringComparison.Ordinal))
                || string.Equals(entry.Sha1, package.Sha1, StringComparison.OrdinalIgnoreCase)
                || string.Equals(StripDisabled(entry.FileName), StripDisabled(package.FileName), StringComparison.OrdinalIgnoreCase))).ToArray();
    }

    private static string? ExtractInstalledVersion(ContentEntry entry, string kind)
    {
        if (kind == "mods")
            return entry.Metadata?["version"]?.ToString() ?? entry.Tracking?["versionId"]?.ToString();
        return entry.Tracking?["versionId"]?.ToString() ?? entry.FileName;
    }

    private static IReadOnlyList<ResolvedCatalogPackage> CollectDependencies(string rootId, IReadOnlyDictionary<string, ResolvedCatalogPackage> byId)
    {
        var result = new List<ResolvedCatalogPackage>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { rootId };
        void Walk(string id)
        {
            if (!byId.TryGetValue(id, out var pkg))
                return;
            foreach (var req in pkg.Artifact.Requires)
            {
                if (!seen.Add(req.Id))
                    continue;
                Walk(req.Id);
                if (byId.TryGetValue(req.Id, out var dep))
                    result.Add(dep);
            }
        }

        Walk(rootId);
        return result;
    }

    private static bool IsReusableSharedDependency(
        ResolvedCatalogPackage package,
        ContentEntry[] existing,
        string minecraftVersion,
        IReadOnlyList<ResolvedCatalogPackage> consumers)
    {
        if (existing.Length != 1 || !existing[0].Enabled)
            return false;
        if (!string.IsNullOrWhiteSpace(existing[0].Sha1) && string.Equals(existing[0].Sha1, package.Sha1, StringComparison.OrdinalIgnoreCase))
            return true;
        if (existing[0].Metadata?["depends"]?["minecraft"] is { } gameRange && !BundledGameRangeMatches(minecraftVersion, gameRange))
            return false;
        var existingVersion = existing[0].Metadata?["version"]?.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(existingVersion))
            return false;
        foreach (var consumer in consumers)
        {
            var req = consumer.Artifact.Requires.FirstOrDefault(r => string.Equals(r.Id, package.Id, StringComparison.Ordinal));
            if (req is null)
                continue;
            if (!BundledGameRangeMatches(existingVersion, JsonValue.Create(req.VersionRange)))
                return false;
        }

        return true;
    }

    private static bool IsCatalogPlatform(string? platform) => platform is "rodel-catalog" or "builtin";
    private static string StripDisabled(string fileName) => fileName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) ? fileName[..^9] : fileName;
    private static string? ModId(ContentEntry entry) => ContentService.GetModIdentity(entry.Metadata);

    private static bool BundledGameRangeMatches(string version, JsonNode range)
    {
        if (range is JsonArray alternatives) return alternatives.Any(item => item is not null && BundledGameRangeMatches(version, item));
        if (range is not JsonValue value || !value.TryGetValue<string>(out var text)) return false;
        // Fabric's bare trailing '-' includes prereleases of a stable numeric boundary.
        // This catalog selects stable releases only; named prereleases remain unsupported here.
        var stableRange = string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(token => token.TrimEnd('-')));
        return DependencyRangeMatches(version, JsonValue.Create(stableRange)) == true;
    }
}