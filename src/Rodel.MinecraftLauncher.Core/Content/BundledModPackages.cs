// Copyright (c) Richasy. All rights reserved.

using Rodel.MinecraftLauncher.Core.Downloads;
using Rodel.MinecraftLauncher.Core.Storage;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Rodel.MinecraftLauncher.Core.Content;

/// <summary>Top-level static catalog published on GitHub Releases by Rodel.MinecraftMods.</summary>
internal sealed record OpenModCatalogDocument
{
    public int SchemaVersion { get; init; }
    public string? GeneratedAt { get; init; }
    public string? ReleaseTag { get; init; }
    public string? Repository { get; init; }
    public OpenModCatalogEntry[] Entries { get; init; } = [];
}

/// <summary>Describes one open-source mod or resource pack entry in catalog.json.</summary>
internal sealed record OpenModCatalogEntry
{
    public string Id { get; init; } = string.Empty;
    public string Kind { get; init; } = "mods";
    public string Name { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string? SummaryZh { get; init; }
    public bool Visible { get; init; } = true;
    public string Source { get; init; } = "monorepo";
    public string? Homepage { get; init; }
    public string? IconUrl { get; init; }
    public string? License { get; init; }
    public OpenModCatalogArtifact[] Artifacts { get; init; } = [];
}

/// <summary>Describes one downloadable binary artifact matching specific Minecraft versions and loaders.</summary>
internal sealed record OpenModCatalogArtifact
{
    public string[] MinecraftVersions { get; init; } = [];
    public string[] Loaders { get; init; } = [];
    public string Version { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string DownloadUrl { get; init; } = string.Empty;
    public string Sha1 { get; init; } = string.Empty;
    public string Sha256 { get; init; } = string.Empty;
    public long Size { get; init; }
    public string MetadataFormat { get; init; } = string.Empty;
    public OpenModCatalogRequirement[] Requires { get; init; } = [];
    public JsonObject? Metadata { get; init; }
}

/// <summary>Declares one required dependency for an artifact.</summary>
internal sealed record OpenModCatalogRequirement
{
    public string Id { get; init; } = string.Empty;
    public string VersionRange { get; init; } = "*";
}

/// <summary>Stores ETag and timestamp metadata alongside a cached catalog.json copy.</summary>
internal sealed record OpenModCatalogCacheMeta
{
    public string Source { get; init; } = string.Empty;
    public string? ETag { get; init; }
    public DateTimeOffset FetchedAtUtc { get; init; }
}

/// <summary>Pairs a catalog entry with its exact resolved artifact for a given instance runtime.</summary>
internal sealed record ResolvedCatalogPackage(
    OpenModCatalogEntry Entry,
    OpenModCatalogArtifact Artifact,
    string MinecraftVersion,
    string Loader)
{
    internal string Id => Entry.Id;
    internal string Kind => Entry.Kind;
    internal string Name => Entry.Name;
    internal string Version => Artifact.Version;
    internal string FileName => Artifact.FileName;
    internal string DownloadUrl => Artifact.DownloadUrl;
    internal string Sha1 => Artifact.Sha1;
    internal string Sha256 => Artifact.Sha256;
    internal long Size => Artifact.Size;
    internal bool Visible => Entry.Visible;

    internal JsonObject BuildDependenciesObject()
    {
        var obj = new JsonObject();
        foreach (var req in Artifact.Requires)
            obj[req.Id] = JsonValue.Create(string.IsNullOrWhiteSpace(req.VersionRange) ? "*" : req.VersionRange);
        return obj;
    }

    internal JsonObject BuildMetadataObject() => Artifact.Metadata?.DeepClone().AsObject() ?? new JsonObject
    {
        ["id"] = Entry.Id,
        ["name"] = Entry.Name,
        ["version"] = Artifact.Version
    };
}

/// <summary>Fetches, caches (with ETag revalidation), validates, and resolves the open-source mods and resource packs catalog.</summary>
internal static class OpenModCatalogClient
{
    internal const string DefaultCatalogUrl = "https://github.com/Richasy/Rodel.MinecraftMods/releases/latest/download/catalog.json";
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan FreshLifetime = TimeSpan.FromMinutes(5);

    internal static string ResolveSource(LauncherPaths paths) => string.IsNullOrWhiteSpace(paths.ModsCatalogSource)
        ? DefaultCatalogUrl
        : paths.ModsCatalogSource.Trim();

    internal static async Task<(OpenModCatalogDocument Document, bool FromCache)> FetchAsync(
        LauncherPaths paths,
        bool forceRefresh,
        CancellationToken ct)
    {
        var source = ResolveSource(paths);

        // Support direct local file paths or file:// URIs for offline fixtures and automated testing.
        if (TryResolveLocalPath(source, out var localPath))
        {
            using var stream = File.OpenRead(localPath);
            var localDoc = await JsonSerializer.DeserializeAsync(stream, BundledModJsonContext.Default.OpenModCatalogDocument, ct).ConfigureAwait(false)
                ?? throw new InvalidDataException("The open-source catalog file is empty.");
            Validate(localDoc, allowFileDownloadUrls: true);
            return (localDoc, false);
        }

        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
            throw new InvalidDataException($"Invalid open-source catalog source: {source}");

        var cacheRoot = Path.Combine(paths.CacheDirectory, "rodel-catalog");
        Directory.CreateDirectory(cacheRoot);
        var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)))[..24];
        var dataPath = Path.Combine(cacheRoot, key + ".json");
        var metaPath = Path.Combine(cacheRoot, key + ".meta.json");
        var gate = Gates.GetOrAdd(dataPath, static _ => new SemaphoreSlim(1, 1));

        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var (cachedDoc, cachedMeta) = await TryReadCacheAsync(dataPath, metaPath, ct).ConfigureAwait(false);
            var now = DateTimeOffset.UtcNow;
            if (!forceRefresh && cachedDoc is not null && cachedMeta is not null && now - cachedMeta.FetchedAtUtc < FreshLifetime)
                return (cachedDoc, true);

            try
            {
                using var lease = await ResourceLease.AcquireAsync(dataPath, ct).ConfigureAwait(false);
                var client = NetworkSettings.Client(paths, NetworkSettings.MetadataTimeout(paths));
                var timeout = NetworkSettings.MetadataTimeout(paths);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(timeout);

                var cachedEtag = cachedMeta?.ETag;
                using var response = await DownloadRequests.SendAsync(
                    client: client,
                    uri: uri,
                    headersForUri: null,
                    configure: request =>
                    {
                        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                        if (!string.IsNullOrWhiteSpace(cachedEtag) && EntityTagHeaderValue.TryParse(cachedEtag, out var parsed))
                            request.Headers.IfNoneMatch.Add(parsed);
                    },
                    ct: deadline.Token).ConfigureAwait(false);

                if (response.StatusCode == HttpStatusCode.NotModified && cachedDoc is not null)
                {
                    var updatedMeta = new OpenModCatalogCacheMeta
                    {
                        Source = uri.AbsoluteUri,
                        ETag = response.Headers.ETag?.ToString() ?? cachedEtag,
                        FetchedAtUtc = DateTimeOffset.UtcNow,
                    };
                    await WriteCacheMetaAsync(metaPath, updatedMeta, ct).ConfigureAwait(false);
                    return (cachedDoc, true);
                }

                response.EnsureSuccessStatusCode();
                var payload = await response.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(false);
                var freshDoc = JsonSerializer.Deserialize(payload, BundledModJsonContext.Default.OpenModCatalogDocument)
                    ?? throw new InvalidDataException("The remote catalog response is empty.");
                Validate(freshDoc, allowFileDownloadUrls: false);

                var nextMeta = new OpenModCatalogCacheMeta
                {
                    Source = uri.AbsoluteUri,
                    ETag = response.Headers.ETag?.ToString(),
                    FetchedAtUtc = DateTimeOffset.UtcNow,
                };
                try
                {
                    await WriteBytesAtomicAsync(dataPath, payload, ct).ConfigureAwait(false);
                    await WriteCacheMetaAsync(metaPath, nextMeta, ct).ConfigureAwait(false);
                }
                catch (Exception ioFailure) when (ioFailure is IOException or UnauthorizedAccessException)
                {
                    // Cache write failures must not block a valid freshly downloaded catalog.
                }

                return (freshDoc, false);
            }
            catch (Exception failure) when (!forceRefresh && cachedDoc is not null
                && (failure is HttpRequestException or IOException or JsonException or InvalidDataException
                    || (failure is OperationCanceledException && !ct.IsCancellationRequested)))
            {
                return (cachedDoc, true);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    internal static IReadOnlyList<ResolvedCatalogPackage> ResolvePackages(OpenModCatalogDocument document, ContentCompatibility context)
    {
        var resolved = new List<ResolvedCatalogPackage>();
        var mc = context.MinecraftVersion;
        var loader = context.Loader;
        if (string.IsNullOrWhiteSpace(mc))
            return resolved;

        foreach (var entry in document.Entries)
        {
            var artifact = MatchArtifact(entry, mc, loader);
            if (artifact is null)
                continue;
            var effectiveLoader = entry.Kind == "resourcepacks"
                ? (artifact.Loaders.Contains("*", StringComparer.OrdinalIgnoreCase) ? "*" : loader ?? "*")
                : loader!;
            resolved.Add(new(entry, artifact, mc, effectiveLoader));
        }

        return resolved;
    }

    internal static OpenModCatalogArtifact? MatchArtifact(OpenModCatalogEntry entry, string? minecraftVersion, string? loader)
    {
        if (string.IsNullOrWhiteSpace(minecraftVersion))
            return null;
        foreach (var artifact in entry.Artifacts)
        {
            if (!artifact.MinecraftVersions.Any(v => string.Equals(v, minecraftVersion, StringComparison.OrdinalIgnoreCase)))
                continue;
            if (entry.Kind == "resourcepacks")
            {
                if (artifact.Loaders.Length == 0
                    || artifact.Loaders.Any(l => l == "*" || string.Equals(l, loader, StringComparison.OrdinalIgnoreCase)))
                    return artifact;
            }
            else if (!string.IsNullOrWhiteSpace(loader)
                && artifact.Loaders.Any(l => string.Equals(l, loader, StringComparison.OrdinalIgnoreCase)))
            {
                return artifact;
            }
        }

        return null;
    }

    internal static IReadOnlyList<string> CollectRuntimeTargets(OpenModCatalogDocument document)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in document.Entries.Where(e => e.Visible))
        {
            foreach (var artifact in entry.Artifacts)
            {
                foreach (var mc in artifact.MinecraftVersions)
                {
                    foreach (var loader in artifact.Loaders)
                    {
                        var label = loader == "*" ? mc + " / all" : mc + " / " + loader;
                        set.Add(label);
                    }
                }
            }
        }

        return [.. set.Order(StringComparer.OrdinalIgnoreCase)];
    }

    internal static IReadOnlyList<string> CollectMinecraftVersions(OpenModCatalogDocument document, string? loader)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in document.Entries.Where(e => e.Visible))
        {
            foreach (var artifact in entry.Artifacts)
            {
                if (string.IsNullOrWhiteSpace(loader)
                    || artifact.Loaders.Any(l => l == "*" || string.Equals(l, loader, StringComparison.OrdinalIgnoreCase)))
                {
                    foreach (var mc in artifact.MinecraftVersions)
                        set.Add(mc);
                }
            }
        }

        return [.. set.Order(StringComparer.OrdinalIgnoreCase)];
    }

    internal static string? ComputeIncompatibility(OpenModCatalogDocument document, ContentCompatibility context, IReadOnlyList<ResolvedCatalogPackage> resolved)
    {
        if (resolved.Any(item => item.Visible))
            return null;
        var hasLoader = !string.IsNullOrWhiteSpace(context.Loader) && document.Entries.Where(e => e.Visible)
            .SelectMany(e => e.Artifacts)
            .Any(a => a.Loaders.Any(l => l == "*" || string.Equals(l, context.Loader, StringComparison.OrdinalIgnoreCase)));
        return !hasLoader ? "loader" : "minecraft-version";
    }

    internal static bool TryResolveLocalPath(string source, out string localPath)
    {
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri))
        {
            if (uri.IsFile)
            {
                localPath = uri.LocalPath;
                return true;
            }

            if (uri.Scheme is "http" or "https")
            {
                localPath = string.Empty;
                return false;
            }
        }

        localPath = Path.GetFullPath(source);
        return true;
    }

    private static void Validate(OpenModCatalogDocument doc, bool allowFileDownloadUrls)
    {
        if (doc.SchemaVersion != 1 || doc.Entries is null || doc.Entries.Length == 0)
            throw new InvalidDataException("The open-source catalog schema is unsupported or empty.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in doc.Entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Id) || !ids.Add(entry.Id)
                || entry.Kind is not ("mods" or "resourcepacks")
                || string.IsNullOrWhiteSpace(entry.Name)
                || entry.Artifacts is null || entry.Artifacts.Length == 0)
            {
                throw new InvalidDataException("The open-source catalog contains an invalid entry.");
            }

            foreach (var artifact in entry.Artifacts)
            {
                if (artifact is null || artifact.MinecraftVersions is null || artifact.MinecraftVersions.Length == 0
                    || artifact.Loaders is null || artifact.Loaders.Length == 0
                    || string.IsNullOrWhiteSpace(artifact.Version)
                    || string.IsNullOrWhiteSpace(artifact.FileName)
                    || artifact.FileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                    || artifact.FileName.Contains('/') || artifact.FileName.Contains('\\')
                    || artifact.FileName is "." or ".."
                    || artifact.Size <= 0
                    || !IsHex(artifact.Sha1, 40)
                    || !IsHex(artifact.Sha256, 64)
                    || !Uri.TryCreate(artifact.DownloadUrl, UriKind.Absolute, out var dlUri)
                    || !(dlUri.Scheme is "https" or "http" || (allowFileDownloadUrls && dlUri.IsFile)))
                {
                    throw new InvalidDataException($"The open-source catalog contains an invalid artifact for '{entry.Id}'.");
                }
            }
        }
    }

    private static bool IsHex(string? value, int length)
    {
        if (value is null || value.Length != length)
            return false;
        foreach (var ch in value)
        {
            if (!Uri.IsHexDigit(ch))
                return false;
        }

        return true;
    }

    private static async Task<(OpenModCatalogDocument? Doc, OpenModCatalogCacheMeta? Meta)> TryReadCacheAsync(
        string dataPath,
        string metaPath,
        CancellationToken ct)
    {
        if (!File.Exists(dataPath))
            return (null, null);
        try
        {
            using var dataStream = File.OpenRead(dataPath);
            var doc = await JsonSerializer.DeserializeAsync(dataStream, BundledModJsonContext.Default.OpenModCatalogDocument, ct).ConfigureAwait(false);
            if (doc is null)
                return (null, null);
            Validate(doc, allowFileDownloadUrls: false);

            OpenModCatalogCacheMeta? meta = null;
            if (File.Exists(metaPath))
            {
                using var metaStream = File.OpenRead(metaPath);
                meta = await JsonSerializer.DeserializeAsync(metaStream, BundledModJsonContext.Default.OpenModCatalogCacheMeta, ct).ConfigureAwait(false);
            }

            return (doc, meta);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return (null, null);
        }
    }

    private static async Task WriteCacheMetaAsync(string metaPath, OpenModCatalogCacheMeta meta, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(meta, BundledModJsonContext.Default.OpenModCatalogCacheMeta);
        await WriteBytesAtomicAsync(metaPath, bytes, ct).ConfigureAwait(false);
    }

    private static async Task WriteBytesAtomicAsync(string destination, byte[] bytes, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
            File.Move(temp, destination, overwrite: true);
        }
        catch
        {
            if (File.Exists(temp))
                File.Delete(temp);
            throw;
        }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(OpenModCatalogDocument))]
[JsonSerializable(typeof(OpenModCatalogCacheMeta))]
internal partial class BundledModJsonContext : JsonSerializerContext;