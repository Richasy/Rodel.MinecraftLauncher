using Rodel.MinecraftLauncher.Core.Application;
using Rodel.MinecraftLauncher.Core.Content;
using Rodel.MinecraftLauncher.Core.Storage;
using Rodel.MinecraftLauncher.Core.Tests.Infrastructure;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Rodel.MinecraftLauncher.Core.Tests;

/// <summary>Exercises the online open-source catalog (ETag caching, checksum verification, dependency closure, mixed mod/resourcepack installs, and upgrade safety) through isolated Core storage.</summary>
[TestClass]
[DoNotParallelize]
public sealed class BundledModTests
{
    /// <summary>Review: a manually switched launch profile can leave a stale configured loader. Reading real inherited metadata must prevent choosing Fabric bytes for Forge while preserving the stored preference and explicit content filters.</summary>
    [TestMethod]
    public Task RuntimeMetadata_OverridesStaleLoaderPreference_WithoutRewritingSettings()
        => ReportStorage.RunAsync(async paths =>
        {
            var ct = TestContext.CancellationToken;
            var client = new LauncherClient(paths);
            var instance = await client.Instances.CreateAsync("manual-runtime", "custom-profile", ct);
            await client.Settings.SetAsync("loader", JsonValue.Create("fabric"), instance, ct);
            var versions = Path.Combine(instance.MinecraftDirectory, "versions");
            Directory.CreateDirectory(Path.Combine(versions, "custom-profile"));
            Directory.CreateDirectory(Path.Combine(versions, "26.3"));
            await File.WriteAllTextAsync(Path.Combine(versions, "custom-profile", "custom-profile.json"), """
                {"id":"custom-profile","inheritsFrom":"26.3","libraries":[{"name":"net.minecraftforge:fmlloader:26.3-66.1.0"}]}
                """, ct);
            await File.WriteAllTextAsync(Path.Combine(versions, "26.3", "26.3.json"), """{"id":"26.3"}""", ct);

            var context = await client.GetContentContextAsync(instance.Id, ct: ct);
            Assert.AreEqual("26.3", context.MinecraftVersion);
            Assert.AreEqual("forge", context.Loader);
            Assert.AreEqual("version-metadata", context.LoaderSource);
            Assert.AreEqual("fabric", client.Settings.GetEffective(instance).Values["loader"]!.GetValue<string>());
            var explicitFilter = await client.GetContentContextAsync(instance.Id, loader: "quilt", ct: ct);
            Assert.AreEqual("quilt", explicitFilter.Loader, "An explicit search filter is a separate caller choice.");
        });

    /// <summary>Verifies ETag If-None-Match 304 revalidation, fresh cache hit, remote release update, and offline cache fallback.</summary>
    [TestMethod]
    public Task Catalog_EtagRevalidation_AndOfflineFallback()
        => RunWithCatalogAsync(async (paths, server) =>
        {
            var ct = TestContext.CancellationToken;
            var client = new LauncherClient(paths);
            var instance = await client.Instances.CreateAsync("etag-instance", "26.4", ct);
            await client.Settings.SetAsync("loader", JsonValue.Create("fabric"), instance, ct);

            var first = await client.GetBundledModsAsync(instance.Id, ct);
            Assert.IsFalse(first.FromCache);
            Assert.AreEqual("v0.1.0", first.ReleaseTag);
            Assert.AreEqual(1, server.CatalogRequests);

            // Within fresh cache TTL, repeated browse must not hit HTTP again.
            var warm = await client.GetBundledModsAsync(instance.Id, ct);
            Assert.IsTrue(warm.FromCache);
            Assert.AreEqual(1, server.CatalogRequests);

            // Forced refresh sends If-None-Match and honors 304 Not Modified.
            var revalidated = await client.GetBundledModsAsync(instance.Id, null, ct, forceRefresh: true);
            Assert.IsTrue(revalidated.FromCache);
            Assert.AreEqual(2, server.CatalogRequests);
            Assert.AreEqual(1, server.NotModifiedResponses);

            // Publishing a new release tag & ETag must download the updated catalog.
            server.PublishCatalog("v0.2.0", "\"etag-v0.2.0\"", rodelUiVersion: "0.2.0+26.4");
            var updated = await client.GetBundledModsAsync(instance.Id, null, ct, forceRefresh: true);
            Assert.IsFalse(updated.FromCache);
            Assert.AreEqual("v0.2.0", updated.ReleaseTag);
            Assert.AreEqual("0.2.0+26.4", updated.Mods.Single(m => m.Id == "rodel_ui").Version);

            // Expire fresh TTL and shut down server: non-forced browse falls back to cached catalog, forced refresh fails.
            var cacheDir = Path.Combine(paths.CacheDirectory, "rodel-catalog");
            foreach (var metaFile in Directory.GetFiles(cacheDir, "*.meta.json"))
            {
                var meta = JsonNode.Parse(await File.ReadAllTextAsync(metaFile, ct))!.AsObject();
                meta["fetchedAtUtc"] = DateTimeOffset.UtcNow.AddHours(-2).ToString("O");
                await File.WriteAllTextAsync(metaFile, meta.ToJsonString(), ct);
            }

            server.Stop();
            var offlineFallback = await client.GetBundledModsAsync(instance.Id, null, ct, forceRefresh: false);
            Assert.IsTrue(offlineFallback.FromCache);
            Assert.AreEqual("v0.2.0", offlineFallback.ReleaseTag);

            await Assert.ThrowsAsync<HttpRequestException>(() => client.GetBundledModsAsync(instance.Id, null, ct, forceRefresh: true));
        });

    /// <summary>Verifies multi-loader dependency closure (including hidden runtime dependencies and Iris+Sodium) and mixed mod + resource pack installation in one transaction.</summary>
    [TestMethod]
    [DataRow("26.4", "fabric", "rodel_ui,rodel_material", "rodel_ui_runtime,fabric-api,rodel_ui,rodel_material")]
    [DataRow("26.4", "fabric", "iris", "sodium,fabric-api,iris")]
    [DataRow("26.4", "fabric", "rodel_ai", "rodel_ui_runtime,fabric-api,rodel_ai")]
    [DataRow("26.3", "fabric", "worldreroll", "fabric-api,worldreroll")]
    [DataRow("26.3", "forge", "rodel_ai", "rodel_ai")]
    [DataRow("26.3", "neoforge", "bettertools", "bettertools")]
    [DataRow("26.4", "vanilla", "rodel_material", "rodel_material")]
    public Task Selection_InstallsCatalogDependencyClosure_AndReusesItsIdentity(string minecraftVersion, string loader, string selectedCsv, string expectedCsv)
        => RunWithCatalogAsync(async (paths, _) =>
        {
            var ct = TestContext.CancellationToken;
            var client = new LauncherClient(paths);
            var instance = await client.Instances.CreateAsync("catalog-install", minecraftVersion, ct);
            if (loader != "vanilla")
                await client.Settings.SetAsync("loader", JsonValue.Create(loader), instance, ct);

            var selectedIds = selectedCsv.Split(',');
            var expectedIds = expectedCsv.Split(',');
            var modsDir = Path.Combine(instance.GameDirectory, "mods");
            Directory.CreateDirectory(modsDir);
            var unrelated = Path.Combine(modsDir, "unrelated-user-mod.jar");
            WriteMod(unrelated, "unrelated_user_mod", "1.0.0", loader: loader == "vanilla" ? "fabric" : loader);
            var originalUnrelated = await File.ReadAllBytesAsync(unrelated, ct);

            var review = await client.ReviewBundledModsAsync(instance.Id, selectedIds, ct);
            CollectionAssert.AreEquivalent(expectedIds, review.Plan!.Nodes.Select(node => node.ProjectId).ToArray());
            Assert.HasCount(1, Directory.GetFiles(modsDir), "Reviewing must not install files.");

            var receipt = (ContentInstallReceipt)await client.ApplyContentReviewAsync(instance.Id, review.Id, ct);
            Assert.HasCount(expectedIds.Length, receipt.Installed);
            Assert.IsTrue(receipt.Installed.All(entry => entry.Platform == "rodel-catalog" && entry.Enabled));

            var catalog = await client.GetBundledModsAsync(instance.Id, ct);
            await Assert.ThrowsAsync<ArgumentException>(() => client.ReviewBundledModsAsync(instance.Id, ["rodel_ui_runtime"], ct));
            foreach (var id in selectedIds)
            {
                var entry = catalog.Mods.Single(m => m.Id == id);
                Assert.IsTrue(entry.Installed);
                Assert.IsFalse(entry.UpdateAvailable);
            }

            // Disabling an installed mod must flip Installed to false and flag UpdateAvailable without touching cache.
            if (selectedIds.Contains("rodel_ai") || selectedIds.Contains("rodel_ui") || selectedIds.Contains("iris") || selectedIds.Contains("worldreroll") || selectedIds.Contains("bettertools"))
            {
                var primaryModId = selectedIds.First(id => id != "rodel_material");
                var installedMod = receipt.Installed.Single(e => e.Kind == "mods" && (e.Metadata?["id"] ?? e.Metadata?["modId"])?.ToString() == primaryModId);
                var disabled = (ContentEntry)await client.SetContentEnabledAsync(instance.Id, [installedMod.FileName], false, cancellationToken: ct);
                var afterDisable = await client.GetBundledModsAsync(instance.Id, ct);
                Assert.IsFalse(afterDisable.Mods.Single(m => m.Id == primaryModId).Installed);
                Assert.IsTrue(afterDisable.Mods.Single(m => m.Id == primaryModId).UpdateAvailable);

                await client.SetContentEnabledAsync(instance.Id, [disabled.FileName], true, cancellationToken: ct);
                Assert.IsTrue((await client.GetBundledModsAsync(instance.Id, ct)).Mods.Single(m => m.Id == primaryModId).Installed);
            }

            // Repeated install must remain idempotent without suffixed duplicates and leave unrelated files untouched.
            var repeated = await client.ReviewBundledModsAsync(instance.Id, selectedIds, ct);
            await client.ApplyContentReviewAsync(instance.Id, repeated.Id, ct);
            var expectedModCount = receipt.Installed.Count(e => e.Kind == "mods") + 1;
            Assert.HasCount(expectedModCount, Directory.GetFiles(modsDir), "Repeated install must not create suffixed duplicates.");
            CollectionAssert.AreEqual(originalUnrelated, await File.ReadAllBytesAsync(unrelated, ct));
        });

    /// <summary>Verifies tampered artifact bytes fail SHA-1/SHA-256 verification cleanly without modifying the instance.</summary>
    [TestMethod]
    public Task Apply_RejectsTamperedChecksum_WithoutModifyingInstance()
        => RunWithCatalogAsync(async (paths, server) =>
        {
            var ct = TestContext.CancellationToken;
            var client = new LauncherClient(paths);
            var instance = await client.Instances.CreateAsync("tamper-check", "26.4", ct);
            await client.Settings.SetAsync("loader", JsonValue.Create("fabric"), instance, ct);

            var review = await client.ReviewBundledModsAsync(instance.Id, ["rodel_ai"], ct);
            server.TamperFile("rodel-ai-0.1.0+26.4-fabric.jar", Encoding.UTF8.GetBytes("corrupted-bytes"));

            await Assert.ThrowsAsync<IOException>(() => client.ApplyContentReviewAsync(instance.Id, review.Id, ct));
            var modsDir = Path.Combine(instance.GameDirectory, "mods");
            Assert.IsFalse(Directory.Exists(modsDir) && Directory.EnumerateFiles(modsDir).Any(), "Tampered downloads must not leave partial files in mods/.");
        });

    /// <summary>Verifies renamed disabled mods, legacy builtin provenance upgrades, resource pack updates, and filename collision preservation.</summary>
    [TestMethod]
    [DataRow("fabric", "0.0.1")]
    [DataRow("forge", "0.1.0+26.3")]
    [DataRow("neoforge", "0.1.0+26.3")]
    public Task Install_ReplacesRenamedDisabledMod_AndPreservesFilenameCollision(string loader, string oldVersion)
        => RunWithCatalogAsync(async (paths, _) =>
        {
            var ct = TestContext.CancellationToken;
            var client = new LauncherClient(paths);
            var instance = await client.Instances.CreateAsync("catalog-upgrade", "26.3", ct);
            await client.Settings.SetAsync("loader", JsonValue.Create(loader), instance, ct);

            var probe = await client.ReviewBundledModsAsync(instance.Id, ["worldreroll"], ct);
            var mods = Path.Combine(instance.GameDirectory, "mods");
            Directory.CreateDirectory(mods);
            var old = Path.Combine(mods, "renamed-old.jar.disabled");
            WriteMod(old, "worldreroll", oldVersion, loader: loader);
            var collision = Path.Combine(mods, probe.Plan!.Nodes.Single(node => node.ProjectId == "worldreroll").FileName);
            WriteMod(collision, "unrelated", "1.0", loader: loader);
            var originalCollision = await File.ReadAllBytesAsync(collision, ct);

            var before = await client.GetBundledModsAsync(instance.Id, ct);
            var beforeMod = before.Mods.Single(m => m.Id == "worldreroll");
            Assert.IsFalse(beforeMod.Installed);
            Assert.IsTrue(beforeMod.UpdateAvailable);
            Assert.AreEqual(oldVersion, beforeMod.InstalledVersion);

            var review = await client.ReviewBundledModsAsync(instance.Id, ["worldreroll"], ct);
            await client.ApplyContentReviewAsync(instance.Id, review.Id, ct);
            Assert.IsFalse(File.Exists(old));
            var files = await client.ListContentAsync(instance.Id, cancellationToken: ct);
            var installed = files.Where(entry => entry.Metadata is JsonObject metadata && (metadata["id"] ?? metadata["modId"])?.ToString() == "worldreroll").ToArray();
            Assert.HasCount(1, installed);
            Assert.IsTrue(installed[0].Enabled);
            CollectionAssert.AreEqual(originalCollision, await File.ReadAllBytesAsync(collision, ct));
            var after = await client.GetBundledModsAsync(instance.Id, ct);
            Assert.IsTrue(after.Mods.Single(mod => mod.Id == "worldreroll").Installed);
            Assert.IsFalse(after.Mods.Single(mod => mod.Id == "worldreroll").UpdateAvailable);
        });

    /// <summary>Verifies resource pack version upgrades replace the previous ZIP and preserve options.txt selection.</summary>
    [TestMethod]
    public Task ResourcePack_Update_ReplacesPreviousZip_AndPreservesSelection()
        => RunWithCatalogAsync(async (paths, server) =>
        {
            var ct = TestContext.CancellationToken;
            var client = new LauncherClient(paths);
            var instance = await client.Instances.CreateAsync("rp-upgrade", "26.4", ct);

            var initialReview = await client.ReviewBundledModsAsync(instance.Id, ["rodel_material"], ct);
            await client.ApplyContentReviewAsync(instance.Id, initialReview.Id, ct);
            await client.SetResourcePackUsageAsync(instance.Id, "Rodel-Material-32x-PBR.zip", true, cancellationToken: ct);

            // Publish v2.1.0 of Rodel Material with different bytes.
            server.PublishCatalog("v0.2.0", "\"etag-rp-v2.1\"", resourcePackVersion: "2.1.0+mc26.4");
            var refreshed = await client.GetBundledModsAsync(instance.Id, null, ct, forceRefresh: true);
            var rp = refreshed.Mods.Single(m => m.Id == "rodel_material");
            Assert.IsFalse(rp.Installed);
            Assert.IsTrue(rp.UpdateAvailable);
            Assert.AreEqual("2.0.0+mc26.4", rp.InstalledVersion);
            Assert.AreEqual("2.1.0+mc26.4", rp.Version);

            var upgradeReview = await client.ReviewBundledModsAsync(instance.Id, ["rodel_material"], ct);
            await client.ApplyContentReviewAsync(instance.Id, upgradeReview.Id, ct);

            var packs = await client.GetResourcePacksAsync(instance.Id, cancellationToken: ct);
            Assert.HasCount(1, packs.Installed);
            Assert.IsTrue(packs.Selected.Any(v => v?.ToString() == "file/Rodel-Material-32x-PBR.zip"));
            var after = await client.GetBundledModsAsync(instance.Id, ct);
            Assert.IsTrue(after.Mods.Single(m => m.Id == "rodel_material").Installed);
        });

    /// <summary>Verifies incompatible runtimes are rejected and frozen reviews fail cleanly when inventory or loader drifts.</summary>
    [TestMethod]
    public Task Review_RejectsIncompatibleRuntime_AndApplyRejectsChangedInventory()
        => RunWithCatalogAsync(async (paths, _) =>
        {
            var ct = TestContext.CancellationToken;
            var client = new LauncherClient(paths);
            var incompatible = await client.Instances.CreateAsync("wrong-version", "1.19.4", ct);
            var mismatch = await Assert.ThrowsAsync<LauncherOperationException>(() => client.ReviewBundledModsAsync(incompatible.Id, ["worldreroll"], ct));
            Assert.AreEqual("BUNDLED_MOD_INCOMPATIBLE", mismatch.Code);

            var instance = await client.Instances.CreateAsync("drift", "26.3", ct);
            await client.Settings.SetAsync("loader", JsonValue.Create("fabric"), instance, ct);
            var review = await client.ReviewBundledModsAsync(instance.Id, ["worldreroll"], ct);
            var mods = Path.Combine(instance.GameDirectory, "mods");
            Directory.CreateDirectory(mods);
            var external = Path.Combine(mods, "external.jar");
            WriteMod(external, "external", "1.0");
            var original = await File.ReadAllBytesAsync(external, ct);
            var failure = await Assert.ThrowsAsync<LauncherOperationException>(() => client.ApplyContentReviewAsync(instance.Id, review.Id, ct));
            Assert.AreEqual("CONTENT_REVIEW_STALE", failure.Code);
            Assert.HasCount(1, Directory.GetFiles(mods));
            CollectionAssert.AreEqual(original, await File.ReadAllBytesAsync(external, ct));

            var switched = await client.Instances.CreateAsync("loader-switch", "26.3", ct);
            await client.Settings.SetAsync("loader", JsonValue.Create("fabric"), switched, ct);
            var frozen = await client.ReviewBundledModsAsync(switched.Id, ["worldreroll"], ct);
            await client.Settings.SetAsync("loader", JsonValue.Create("forge"), switched, ct);
            var changed = await Assert.ThrowsAsync<LauncherOperationException>(() => client.ApplyContentReviewAsync(switched.Id, frozen.Id, ct));
            Assert.AreEqual("CONTENT_REVIEW_STALE", changed.Code);
            Assert.IsFalse(Directory.Exists(Path.Combine(switched.GameDirectory, "mods")) && Directory.EnumerateFiles(Path.Combine(switched.GameDirectory, "mods")).Any());
        });

    /// <summary>Verifies shared dependencies (Fabric API and Sodium) are retained only when both version and Minecraft ranges match.</summary>
    [TestMethod]
    [DataRow(">=26.3- <26.4-", true)]
    [DataRow(">=26.2- <26.3-", false)]
    [DataRow("~26.3-", true)]
    [DataRow("~26.3", true)]
    [DataRow("~26.2-", false)]
    [DataRow("~26.4-", false)]
    [DataRow("~26.3.1-", false)]
    public Task Install_RetainsSharedDependencyOnlyForItsDeclaredGame(string minecraftRange, bool retain)
        => RunWithCatalogAsync(async (paths, _) =>
        {
            var ct = TestContext.CancellationToken;
            var client = new LauncherClient(paths);
            var instance = await client.Instances.CreateAsync("shared-dependency", "26.3", ct);
            await client.Settings.SetAsync("loader", JsonValue.Create("fabric"), instance, ct);
            var mods = Path.Combine(instance.GameDirectory, "mods");
            Directory.CreateDirectory(mods);
            var api = Path.Combine(mods, "fabric-api-newer.jar");
            WriteMod(api, "fabric-api", "0.170.0+26.3", minecraftRange);
            var original = await File.ReadAllBytesAsync(api, ct);
            var review = await client.ReviewBundledModsAsync(instance.Id, ["worldreroll"], ct);
            string[] expected = retain ? ["worldreroll"] : ["fabric-api", "worldreroll"];
            CollectionAssert.AreEquivalent(expected, review.Plan!.Nodes.Select(node => node.ProjectId).ToArray());
            await client.ApplyContentReviewAsync(instance.Id, review.Id, ct);
            Assert.HasCount(2, Directory.GetFiles(mods));
            if (retain) CollectionAssert.AreEqual(original, await File.ReadAllBytesAsync(api, ct));
            else Assert.IsFalse(File.Exists(api), "A newer API for another game must not survive as a duplicate.");
        });

    /// <summary>Verifies an instance with a legacy builtin lockfile entry upgrades cleanly to rodel-catalog without duplicates.</summary>
    [TestMethod]
    public Task LegacyBuiltinLockEntry_UpgradesCleanlyToRodelCatalog()
        => RunWithCatalogAsync(async (paths, _) =>
        {
            var ct = TestContext.CancellationToken;
            var client = new LauncherClient(paths);
            var instance = await client.Instances.CreateAsync("legacy-upgrade", "26.3", ct);
            await client.Settings.SetAsync("loader", JsonValue.Create("forge"), instance, ct);

            var modsDir = Path.Combine(instance.GameDirectory, "mods");
            Directory.CreateDirectory(modsDir);
            var legacyFile = Path.Combine(modsDir, "rodel-ai-old.jar");
            WriteMod(legacyFile, "rodel_ai", "0.0.9+26.3", loader: "forge");
            var legacyLock = new JsonObject
            {
                ["schemaVersion"] = 1,
                ["files"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["path"] = "mods/rodel-ai-old.jar",
                        ["kind"] = "mods",
                        ["platform"] = "builtin",
                        ["projectId"] = "rodel_ai",
                        ["versionId"] = "0.0.9+26.3",
                        ["enabled"] = true,
                    }
                }
            };
            await File.WriteAllTextAsync(Path.Combine(instance.GameDirectory, ".rmcl-content.lock.json"), legacyLock.ToJsonString(), ct);

            var before = await client.GetBundledModsAsync(instance.Id, ct);
            Assert.IsTrue(before.Mods.Single(m => m.Id == "rodel_ai").UpdateAvailable);

            var review = await client.ReviewBundledModsAsync(instance.Id, ["rodel_ai"], ct);
            var receipt = (ContentInstallReceipt)await client.ApplyContentReviewAsync(instance.Id, review.Id, ct);
            Assert.IsFalse(File.Exists(legacyFile));
            Assert.HasCount(1, Directory.GetFiles(modsDir));
            Assert.AreEqual("rodel-catalog", receipt.Installed.Single().Platform);
            Assert.IsTrue((await client.GetBundledModsAsync(instance.Id, ct)).Mods.Single(m => m.Id == "rodel_ai").Installed);
        });

    /// <summary>Verifies Iris Vulkan retains an already-installed compatible Sodium satisfying Fabric's trailing-hyphen lower bound (>=0.9.3-).</summary>
    [TestMethod]
    public Task Iris_RetainsCompatibleSodium_SatisfyingTrailingHyphenPredicate()
        => RunWithCatalogAsync(async (paths, _) =>
        {
            var ct = TestContext.CancellationToken;
            var client = new LauncherClient(paths);
            var instance = await client.Instances.CreateAsync("iris-sodium", "26.4", ct);
            await client.Settings.SetAsync("loader", JsonValue.Create("fabric"), instance, ct);
            var mods = Path.Combine(instance.GameDirectory, "mods");
            Directory.CreateDirectory(mods);
            var sodium = Path.Combine(mods, "sodium-fabric-0.9.5+mc26.4.jar");
            WriteMod(sodium, "sodium", "0.9.5+mc26.4", "~26.4-");
            var original = await File.ReadAllBytesAsync(sodium, ct);

            var review = await client.ReviewBundledModsAsync(instance.Id, ["iris"], ct);
            CollectionAssert.AreEquivalent(new[] { "fabric-api", "iris" }, review.Plan!.Nodes.Select(n => n.ProjectId).ToArray());
            await client.ApplyContentReviewAsync(instance.Id, review.Id, ct);
            CollectionAssert.AreEqual(original, await File.ReadAllBytesAsync(sodium, ct));
        });

    private static async Task RunWithCatalogAsync(Func<LauncherPaths, TestCatalogServer, Task> action)
    {
        using var server = new TestCatalogServer();
        var root = Path.Combine(Environment.CurrentDirectory, ".report-contract-" + Guid.NewGuid().ToString("N"));
        var paths = new LauncherPaths(root, modsCatalogSource: server.CatalogUrl);
        paths.EnsureDirectories();
        try { await action(paths, server); }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void WriteMod(string path, string id, string version, string? minecraft = null, string loader = "fabric")
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        if (loader is "forge" or "neoforge")
        {
            using var metadata = new StreamWriter(archive.CreateEntry(loader == "forge" ? "META-INF/mods.toml" : "META-INF/neoforge.mods.toml").Open());
            metadata.Write($"""
                modLoader="javafml"
                loaderVersion="[1,)"
                license="MIT"
                [[mods]]
                modId="{id}"
                displayName="{id}"
                version="{version}"
                """);
            return;
        }

        using var writer = new StreamWriter(archive.CreateEntry("fabric.mod.json").Open());
        writer.Write(new JsonObject
        {
            ["schemaVersion"] = 1,
            ["id"] = id,
            ["name"] = id,
            ["version"] = version,
            ["depends"] = minecraft is null ? null : new JsonObject { ["minecraft"] = minecraft }
        }.ToJsonString());
    }

    /// <summary>Gets or sets cooperative cancellation supplied by the test runner.</summary>
    public TestContext TestContext { get; set; }

    private sealed class TestCatalogServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly ConcurrentDictionary<string, byte[]> _files = new(StringComparer.Ordinal);
        private readonly Task _loop;
        private volatile byte[] _catalogBytes = [];
        private volatile string _etag = "\"etag-v0.1.0\"";
        private int _catalogRequests;
        private int _notModifiedResponses;

        internal string BaseUrl { get; }
        internal string CatalogUrl => BaseUrl + "catalog.json";
        internal int CatalogRequests => Volatile.Read(ref _catalogRequests);
        internal int NotModifiedResponses => Volatile.Read(ref _notModifiedResponses);

        internal TestCatalogServer()
        {
            var port = ReserveLoopbackPort();
            BaseUrl = $"http://127.0.0.1:{port}/";
            _listener.Prefixes.Add(BaseUrl);
            PublishCatalog("v0.1.0", "\"etag-v0.1.0\"");
            _listener.Start();
            _loop = Task.Run(() => ServeAsync(_cts.Token));
        }

        internal void TamperFile(string fileName, byte[] replacement) => _files[fileName] = replacement;

        internal void PublishCatalog(string releaseTag, string etag, string rodelUiVersion = "0.1.0+26.4", string resourcePackVersion = "2.0.0+mc26.4")
        {
            var entries = new JsonArray
            {
                Entry("rodel_ui_runtime", "mods", "Rodel UI Runtime", "Shared UI runtime.", "共享 UI 运行时。", visible: false, artifacts:
                [
                    ModArtifact("rodel_ui_runtime", "0.1.0+26.4", "26.4", "fabric", "rodel-ui-runtime-0.1.0+26.4.jar", []),
                ]),
                Entry("fabric-api", "mods", "Fabric API", "Official Fabric API.", "官方 Fabric API。", visible: false, source: "external", artifacts:
                [
                    ModArtifact("fabric-api", "0.169.3+26.4", "26.4", "fabric", "fabric-api-0.169.3+26.4.jar", [], mcRange: "~26.4-"),
                    ModArtifact("fabric-api", "0.169.0+26.3", "26.3", "fabric", "fabric-api-0.169.0+26.3.jar", [], mcRange: "~26.3-"),
                ]),
                Entry("sodium", "mods", "Sodium", "Sodium renderer.", "Sodium 渲染优化。", visible: false, source: "external", artifacts:
                [
                    ModArtifact("sodium", "0.9.4+mc26.4", "26.4", "fabric", "sodium-fabric-0.9.4+mc26.4.jar", [], mcRange: "~26.4-"),
                ]),
                Entry("rodel_ui", "mods", "Rodel UI", "Declarative UI overhaul.", "声明式 UI 界面重制。", visible: true, artifacts:
                [
                    ModArtifact("rodel_ui", rodelUiVersion, "26.4", "fabric", $"rodel-ui-{rodelUiVersion}.jar",
                        [("rodel_ui_runtime", ">=0.1.0+26.4"), ("fabric-api", "*")]),
                ]),
                Entry("iris", "mods", "Iris Vulkan", "Vulkan shaders mod.", "Vulkan 光影模组。", visible: true, source: "external", artifacts:
                [
                    ModArtifact("iris", "1.12.3+mc26.4", "26.4", "fabric", "iris-fabric-1.12.3+mc26.4.jar",
                        [("sodium", ">=0.9.3-"), ("fabric-api", "*")]),
                ]),
                Entry("rodel_ai", "mods", "Rodel AI", "In-game AI assistant.", "游戏内 AI 助手。", visible: true, artifacts:
                [
                    ModArtifact("rodel_ai", "0.1.0+26.4", "26.4", "fabric", "rodel-ai-0.1.0+26.4-fabric.jar",
                        [("rodel_ui_runtime", ">=0.1.0+26.4"), ("fabric-api", "*")]),
                    ModArtifact("rodel_ai", "0.1.0+26.3", "26.3", "forge", "rodel-ai-0.1.0+26.3-forge.jar", []),
                ]),
                Entry("worldreroll", "mods", "World Reroll", "Reroll singleplayer worlds.", "一键重随单人世界。", visible: true, artifacts:
                [
                    ModArtifact("worldreroll", "0.1.0+26.3", "26.3", "fabric", "world-reroll-0.1.0+26.3-fabric.jar", [("fabric-api", "*")]),
                    ModArtifact("worldreroll", "0.1.0+26.3", "26.3", "forge", "world-reroll-0.1.0+26.3-forge.jar", []),
                    ModArtifact("worldreroll", "0.1.0+26.3", "26.3", "neoforge", "world-reroll-0.1.0+26.3-neoforge.jar", []),
                ]),
                Entry("bettertools", "mods", "Better Tools", "Transforming tool cube.", "多功能工具魔方。", visible: true, artifacts:
                [
                    ModArtifact("bettertools", "0.1.0+26.3", "26.3", "neoforge", "bettertools-0.1.0+26.3-neoforge.jar", []),
                ]),
                Entry("rodel_material", "resourcepacks", "Rodel Material", "32x stylized PBR pack.", "32x 风格化 PBR 资源包。", visible: true, source: "external", artifacts:
                [
                    ResourcePackArtifact(resourcePackVersion, ["26.4", "26.3"], "Rodel-Material-32x-PBR.zip"),
                ]),
            };

            var doc = new JsonObject
            {
                ["schemaVersion"] = 1,
                ["generatedAt"] = DateTimeOffset.UtcNow.ToString("O"),
                ["releaseTag"] = releaseTag,
                ["repository"] = "Richasy/Rodel.MinecraftMods",
                ["entries"] = entries,
            };
            _catalogBytes = Encoding.UTF8.GetBytes(doc.ToJsonString());
            _etag = etag;
        }

        internal void Stop()
        {
            _cts.Cancel();
            if (_listener.IsListening)
                _listener.Stop();
        }

        public void Dispose()
        {
            Stop();
            _listener.Close();
            try { _loop.Wait(TimeSpan.FromSeconds(2)); } catch { }
            _cts.Dispose();
        }

        private static JsonObject Entry(string id, string kind, string name, string summary, string summaryZh, bool visible, JsonObject[] artifacts, string source = "monorepo")
            => new()
            {
                ["id"] = id,
                ["kind"] = kind,
                ["name"] = name,
                ["summary"] = summary,
                ["summaryZh"] = summaryZh,
                ["visible"] = visible,
                ["source"] = source,
                ["license"] = "MIT",
                ["artifacts"] = new JsonArray(artifacts),
            };

        private JsonObject ModArtifact(string modId, string version, string mc, string loader, string fileName, (string Id, string Range)[] requires, string? mcRange = null)
        {
            var bytes = BuildModZipBytes(modId, version, loader, mcRange);
            _files[fileName] = bytes;
            var reqs = new JsonArray();
            foreach (var (id, range) in requires)
                reqs.Add(new JsonObject { ["id"] = id, ["versionRange"] = range });
            return new JsonObject
            {
                ["minecraftVersions"] = new JsonArray(mc),
                ["loaders"] = new JsonArray(loader),
                ["version"] = version,
                ["fileName"] = fileName,
                ["downloadUrl"] = BaseUrl + "files/" + Uri.EscapeDataString(fileName),
                ["sha1"] = Convert.ToHexStringLower(SHA1.HashData(bytes)),
                ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(bytes)),
                ["size"] = bytes.Length,
                ["metadataFormat"] = loader switch { "forge" => "mods.toml", "neoforge" => "neoforge.mods.toml", _ => "fabric.mod.json" },
                ["requires"] = reqs,
            };
        }

        private JsonObject ResourcePackArtifact(string version, string[] mcVersions, string fileName)
        {
            var bytes = BuildResourcePackZipBytes(version);
            _files[fileName] = bytes;
            var mcArr = new JsonArray();
            foreach (var v in mcVersions) mcArr.Add(v);
            return new JsonObject
            {
                ["minecraftVersions"] = mcArr,
                ["loaders"] = new JsonArray("*"),
                ["version"] = version,
                ["fileName"] = fileName,
                ["downloadUrl"] = BaseUrl + "files/" + Uri.EscapeDataString(fileName),
                ["sha1"] = Convert.ToHexStringLower(SHA1.HashData(bytes)),
                ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(bytes)),
                ["size"] = bytes.Length,
                ["metadataFormat"] = "pack.mcmeta",
                ["requires"] = new JsonArray(),
            };
        }

        private static byte[] BuildModZipBytes(string id, string version, string loader, string? minecraftRange)
        {
            using var ms = new MemoryStream();
            using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                if (loader is "forge" or "neoforge")
                {
                    using var writer = new StreamWriter(archive.CreateEntry(loader == "forge" ? "META-INF/mods.toml" : "META-INF/neoforge.mods.toml").Open());
                    writer.Write($"""
                        modLoader="javafml"
                        loaderVersion="[1,)"
                        license="MIT"
                        [[mods]]
                        modId="{id}"
                        displayName="{id}"
                        version="{version}"
                        """);
                }
                else
                {
                    using var writer = new StreamWriter(archive.CreateEntry("fabric.mod.json").Open());
                    writer.Write(new JsonObject
                    {
                        ["schemaVersion"] = 1,
                        ["id"] = id,
                        ["name"] = id,
                        ["version"] = version,
                        ["depends"] = minecraftRange is null ? null : new JsonObject { ["minecraft"] = minecraftRange },
                    }.ToJsonString());
                }
            }

            return ms.ToArray();
        }

        private static byte[] BuildResourcePackZipBytes(string version)
        {
            using var ms = new MemoryStream();
            using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                using var writer = new StreamWriter(archive.CreateEntry("pack.mcmeta").Open());
                writer.Write(new JsonObject
                {
                    ["pack"] = new JsonObject
                    {
                        ["pack_format"] = 46,
                        ["description"] = "Rodel Material " + version,
                    },
                }.ToJsonString());
            }

            return ms.ToArray();
        }

        private async Task ServeAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync().ConfigureAwait(false); }
                catch { break; }

                try
                {
                    var path = context.Request.Url?.AbsolutePath ?? "/";
                    if (path == "/catalog.json")
                    {
                        Interlocked.Increment(ref _catalogRequests);
                        var etag = _etag;
                        var ifNoneMatch = context.Request.Headers["If-None-Match"];
                        context.Response.Headers["ETag"] = etag;
                        if (!string.IsNullOrWhiteSpace(ifNoneMatch) && string.Equals(ifNoneMatch.Trim(), etag, StringComparison.Ordinal))
                        {
                            Interlocked.Increment(ref _notModifiedResponses);
                            context.Response.StatusCode = (int)HttpStatusCode.NotModified;
                            context.Response.Close();
                            continue;
                        }

                        var payload = _catalogBytes;
                        context.Response.StatusCode = (int)HttpStatusCode.OK;
                        context.Response.ContentType = "application/json";
                        context.Response.ContentLength64 = payload.Length;
                        await context.Response.OutputStream.WriteAsync(payload, ct).ConfigureAwait(false);
                        context.Response.Close();
                    }
                    else if (path.StartsWith("/files/", StringComparison.Ordinal))
                    {
                        var name = Uri.UnescapeDataString(path["/files/".Length..]);
                        if (_files.TryGetValue(name, out var bytes))
                        {
                            context.Response.StatusCode = (int)HttpStatusCode.OK;
                            context.Response.ContentType = "application/octet-stream";
                            context.Response.ContentLength64 = bytes.Length;
                            await context.Response.OutputStream.WriteAsync(bytes, ct).ConfigureAwait(false);
                            context.Response.Close();
                        }
                        else
                        {
                            context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                            context.Response.Close();
                        }
                    }
                    else
                    {
                        context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                        context.Response.Close();
                    }
                }
                catch
                {
                    try { context.Response.Abort(); } catch { }
                }
            }
        }

        private static int ReserveLoopbackPort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
    }
}