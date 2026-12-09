// Copyright (c) Richasy. All rights reserved.

namespace Rodel.MinecraftLauncher.Core.Content;

/// <summary>Describes one required runtime dependency automatically resolved for a catalog item.</summary>
public sealed record BundledModDependency
{
    /// <summary>Gets the dependency mod identifier.</summary>
    public required string Id { get; init; }
    /// <summary>Gets the dependency display name.</summary>
    public required string Name { get; init; }
    /// <summary>Gets the resolved dependency version.</summary>
    public required string Version { get; init; }
    /// <summary>Gets whether a compatible version is already installed and enabled.</summary>
    public bool Installed { get; init; }
}

/// <summary>Describes one open-source mod or resource pack from the catalog and its installation state in the selected instance.</summary>
public sealed record BundledMod
{
    /// <summary>Gets the canonical project or mod identifier used for selection and replacement matching.</summary>
    public required string Id { get; init; }
    /// <summary>Gets the content directory kind ("mods" or "resourcepacks").</summary>
    public string Kind { get; init; } = "mods";
    /// <summary>Gets the package's display name.</summary>
    public required string Name { get; init; }
    /// <summary>Gets the English summary from the catalog.</summary>
    public string Description { get; init; } = string.Empty;
    /// <summary>Gets the Simplified Chinese summary from the catalog.</summary>
    public string DescriptionZh { get; init; } = string.Empty;
    /// <summary>Gets the exact latest catalog version matching this instance.</summary>
    public required string Version { get; init; }
    /// <summary>Gets the declared Minecraft version.</summary>
    public required string MinecraftVersion { get; init; }
    /// <summary>Gets the exact loader for this artifact, or "*" for loader-agnostic resource packs.</summary>
    public required string Loader { get; init; }
    /// <summary>Gets the catalog origin ("monorepo" or "external").</summary>
    public string Source { get; init; } = "monorepo";
    /// <summary>Gets the optional icon URL.</summary>
    public string? IconUrl { get; init; }
    /// <summary>Gets the optional project homepage URL.</summary>
    public string? Homepage { get; init; }
    /// <summary>Gets the SPDX or summary license string.</summary>
    public string? License { get; init; }
    /// <summary>Gets the target archive file name.</summary>
    public string FileName { get; init; } = string.Empty;
    /// <summary>Gets the archive length in bytes.</summary>
    public long Size { get; init; }
    /// <summary>Gets the currently installed version, including disabled packages.</summary>
    public string? InstalledVersion { get; init; }
    /// <summary>Gets whether the exact latest bytes are already installed and enabled.</summary>
    public bool Installed { get; init; }
    /// <summary>Gets whether an older, modified, or disabled version is installed and can be updated.</summary>
    public bool UpdateAvailable { get; init; }
    /// <summary>Gets the other visible catalog items required by this choice.</summary>
    public required IReadOnlyList<string> Requires { get; init; }
    /// <summary>Gets all required dependencies (including hidden shared runtime dependencies) for preview.</summary>
    public IReadOnlyList<BundledModDependency> Dependencies { get; init; } = [];
}

/// <summary>Reports available open-source mods and resource packs against the selected instance's real runtime context.</summary>
public sealed record BundledModCatalog
{
    /// <summary>Gets the owning instance, retained by callers across asynchronous selection.</summary>
    public required string InstanceId { get; init; }
    /// <summary>Gets resolved compatibility evidence, including unknown or manually configured runtime data.</summary>
    public required ContentCompatibility Context { get; init; }
    /// <summary>Gets a known incompatibility reason, or null when no incompatible runtime was established.</summary>
    public string? Incompatibility { get; init; }
    /// <summary>Gets exact Minecraft targets covered by the catalog.</summary>
    public required IReadOnlyList<string> MinecraftVersions { get; init; }
    /// <summary>Gets the exact Minecraft/loader combinations offered by the catalog.</summary>
    public IReadOnlyList<string> RuntimeTargets { get; init; } = [];
    /// <summary>Gets the catalog release tag when reported by the index.</summary>
    public string? ReleaseTag { get; init; }
    /// <summary>Gets whether the catalog response was served from the local ETag cache.</summary>
    public bool FromCache { get; init; }
    /// <summary>Gets the visible catalog choices compatible with this instance; shared dependencies install automatically.</summary>
    public required IReadOnlyList<BundledMod> Mods { get; init; }
}