// Copyright (c) Richasy. All rights reserved.

using Rodel.MinecraftLauncher.App.Controls.Buttons;
using Rodel.MinecraftLauncher.App.Controls.Graphics;
using Rodel.MinecraftLauncher.App.Imaging;
using Rodel.MinecraftLauncher.App.Theming;
using Rodel.MinecraftLauncher.Core.Content;
using Sprout;
using Sprout.Controls;
using Sprout.Graphics;
using Sprout.Layout;
using Sprout.Reconcile;
using Sprout.Widgets;
using System.Globalization;
using static Sprout.Markup;

namespace Rodel.MinecraftLauncher.App.Features.Content;

internal enum RodelCatalogFilter
{
    All,
    Mods,
    ResourcePacks
}

/// <summary>Standalone full-width catalog view for selecting and installing open-source Rodel mods and resource packs.</summary>
internal sealed partial class RodelCatalogPanel : Control
{
    private readonly ContentPage _page;
    private string _selectionInstanceId = string.Empty;

    internal RodelCatalogPanel(ContentPage page)
    {
        _page = page;
        Selected = [];
        Filter = RodelCatalogFilter.All;
    }

    private partial string[] Selected { get; set; }
    internal partial RodelCatalogFilter Filter { get; private set; }
    internal bool FilterEnabled => !_page.State.Active;

    internal void SyncState(ContentState state)
    {
        var catalog = state.BundledMods;
        var targetInstance = catalog?.InstanceId ?? _page.Home.SelectedId;
        if (!string.Equals(_selectionInstanceId, targetInstance, StringComparison.Ordinal))
        {
            _selectionInstanceId = targetInstance;
            if (Selected.Length > 0)
                Selected = [];
            Filter = RodelCatalogFilter.All;
            return;
        }

        if (catalog is null || Selected.Length == 0)
            return;
        var selectable = catalog.Mods.Where(m => !m.Installed).Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var pruned = Selected.Where(selectable.Contains).ToArray();
        if (pruned.Length != Selected.Length)
            Selected = pruned;
    }

    private BundledModCatalog? Catalog => _page.State.BundledMods is { } c && c.InstanceId == _page.Home.SelectedId ? c : null;
    private bool Loading => _page.State.CatalogLoading;
    private string Error => _page.State.BundledModsError;
    private bool CanInteract => _page.CanInstallCatalog && !Loading && Catalog is { Incompatibility: null };
    private static bool PreferChinese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase);

    private string RuntimeBadge
    {
        get
        {
            var parts = new List<string>();
            if (Catalog?.Context.MinecraftVersion is { Length: > 0 } mc)
                parts.Add("MC " + mc);
            if (Catalog?.Context.Loader is { Length: > 0 } loader)
                parts.Add(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(loader));
            if (Catalog?.ReleaseTag is { Length: > 0 } tag)
                parts.Add(tag);
            return parts.Count > 0 ? string.Join(" · ", parts) : _page.Home.Runtime;
        }
    }

    private BundledMod[] FilteredItems
    {
        get
        {
            if (Catalog is null)
                return [];
            return Filter switch
            {
                RodelCatalogFilter.Mods => [.. Catalog.Mods.Where(m => m.Kind == "mods")],
                RodelCatalogFilter.ResourcePacks => [.. Catalog.Mods.Where(m => m.Kind == "resourcepacks")],
                _ => [.. Catalog.Mods],
            };
        }
    }

    private int AllCount => Catalog?.Mods.Count ?? 0;
    private int ModsCount => Catalog?.Mods.Count(m => m.Kind == "mods") ?? 0;
    private int ResourcePacksCount => Catalog?.Mods.Count(m => m.Kind == "resourcepacks") ?? 0;

    internal SegmentedItem[] FilterSegments =>
    [
        new($"{Resources.ContentAllTypes} ({AllCount})") { Automation = new() { AutomationId = "content.catalog.filter.all" } },
        new($"{Resources.ContentMods} ({ModsCount})") { Automation = new() { AutomationId = "content.catalog.filter.mods" } },
        new($"{Resources.ContentResourcePacks} ({ResourcePacksCount})") { Automation = new() { AutomationId = "content.catalog.filter.resourcepacks" } },
    ];

    internal void ChooseFilter(int index)
    {
        Filter = index switch
        {
            1 => RodelCatalogFilter.Mods,
            2 => RodelCatalogFilter.ResourcePacks,
            _ => RodelCatalogFilter.All,
        };
    }

    private void Toggle(BundledMod mod, bool select)
    {
        if (Catalog is null)
            return;
        var ids = Selected.ToHashSet(StringComparer.Ordinal);
        if (select)
        {
            ids.Add(mod.Id);
            foreach (var dependency in mod.Requires)
            {
                if (Catalog.Mods.Any(item => item.Id == dependency && !item.Installed))
                    ids.Add(dependency);
            }
        }
        else
        {
            ids.Remove(mod.Id);
            foreach (var dependent in Catalog.Mods.Where(item => item.Requires.Contains(mod.Id)))
                ids.Remove(dependent.Id);
        }

        Selected = [.. ids];
    }

    private void InstallSelected()
    {
        if (!CanInteract || Selected.Length == 0)
            return;
        var ids = Selected.ToArray();
        Selected = [];
        _page.InstallCatalogItems(ids);
    }

    private long SelectedDownloadBytes
    {
        get
        {
            if (Catalog is null || Selected.Length == 0)
                return 0;
            var selectedSet = Selected.ToHashSet(StringComparer.Ordinal);
            return Catalog.Mods.Where(m => selectedSet.Contains(m.Id)).Sum(m => m.Size);
        }
    }

    private string AutoDependenciesSummary
    {
        get
        {
            if (Catalog is null || Selected.Length == 0)
                return string.Empty;
            var selectedSet = Selected.ToHashSet(StringComparer.Ordinal);
            var autoDeps = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var mod in Catalog.Mods.Where(m => selectedSet.Contains(m.Id)))
            {
                foreach (var dep in mod.Dependencies)
                {
                    if (!dep.Installed && !selectedSet.Contains(dep.Id))
                        autoDeps.TryAdd(dep.Id, $"{dep.Name} {dep.Version}");
                }
            }

            return autoDeps.Count > 0
                ? string.Format(Resources.ContentCatalogAutoDependencies, string.Join(", ", autoDeps.Values))
                : string.Empty;
        }
    }

    private static string Describe(BundledMod mod) => PreferChinese && !string.IsNullOrWhiteSpace(mod.DescriptionZh)
        ? mod.DescriptionZh
        : mod.Description;

    private static string KindLabel(BundledMod mod) => mod.Kind == "resourcepacks"
        ? Resources.ContentResourcePacks
        : Resources.ContentMods;

    private static string StatusText(BundledMod mod)
    {
        if (mod.Installed)
            return Resources.ContentBundledInstalled;
        if (mod.UpdateAvailable)
        {
            return !string.IsNullOrWhiteSpace(mod.InstalledVersion) && mod.InstalledVersion != mod.Version
                ? string.Format(Resources.ContentBundledReplace, mod.InstalledVersion, mod.Version)
                : Resources.ContentCatalogUpdateAvailable;
        }

        return Resources.ContentCatalogNotInstalled;
    }

    private static string DependencyLine(BundledMod mod)
    {
        if (mod.Dependencies.Count == 0)
            return string.Empty;
        var names = mod.Dependencies.Select(dep => dep.Installed ? $"{dep.Name} ✓" : $"{dep.Name} {dep.Version}");
        return string.Format(Resources.ContentCatalogRequires, string.Join(", ", names));
    }

    private RodelCatalogCard[] Cards
    {
        get
        {
            var theme = LauncherAppearance.Capture();
            var items = FilteredItems;
            var canSelect = CanInteract;
            var selectedSet = Selected.ToHashSet(StringComparer.Ordinal);
            return [.. items.Select(mod =>
            {
                var isSelected = mod.Installed || selectedSet.Contains(mod.Id);
                return new RodelCatalogCard(
                    theme,
                    mod.Id,
                    mod.Name,
                    Describe(mod),
                    KindLabel(mod),
                    mod.Version,
                    AppImageCache.FormatSize(mod.Size),
                    mod.License ?? string.Empty,
                    mod.IconUrl,
                    StatusText(mod),
                    DependencyLine(mod),
                    isSelected,
                    mod.Installed,
                    mod.UpdateAvailable,
                    !mod.Installed && canSelect,
                    () => Toggle(mod, !selectedSet.Contains(mod.Id)));
            })];
        }
    }

    private bool ShowInitialLoading => Loading && Catalog is null;
    private bool ShowErrorOnly => !Loading && Catalog is null && Error.Length > 0;
    private bool ShowIncompatible => !Loading && Catalog is { Incompatibility: not null };
    private bool ShowItems => Catalog is { Incompatibility: null } && FilteredItems.Length > 0;
    private bool ShowEmptyFilter => !Loading && Catalog is { Incompatibility: null } && FilteredItems.Length == 0;

    private Ui Body => Grid(
        [GridLength.Star()],
        [GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Star(), GridLength.Auto],
        [
            Border(Grid(
                    [GridLength.Auto, GridLength.Star(), GridLength.Auto],
                    [GridLength.Auto],
                    [
                        LauncherControls.OutlineCommand(
                            Row([
                                LauncherIcons.Line("back", 16f),
                                Text(Resources.ContentCatalogBack)
                            ])
                                .Spacing(6f),
                            _page.CloseCatalog)
                            .MinHeight(36f)
                            .Enabled(!_page.State.Active)
                            .VAlign(VerticalAlignment.Center)
                            .Automation(new()
                            {
                                Name = Resources.ContentCatalogBack,
                                AutomationId = "content.catalog.back"
                            })
                            .Cell(0, 0),
                        Column([
                            Text(Resources.ContentBundledMods)
                                .FontSize(16f).FontWeight(600).Foreground(LauncherTheme.Ink),
                            Text(RuntimeBadge)
                                .FontSize(11f).Foreground(LauncherTheme.Muted)
                                .Visible(RuntimeBadge.Length > 0),
                        ])
                            .Spacing(2f)
                            .VAlign(VerticalAlignment.Center)
                            .Cell(1, 0),
                        LauncherControls.OutlineCommand(
                            Row([
                                LauncherIcons.Line("refresh", 16f),
                                Text(Resources.ContentRefresh)
                            ])
                                .Spacing(6f),
                            _page.RefreshCatalog)
                            .MinHeight(36f)
                            .Enabled(!Loading && !_page.State.Active && _page.HasTarget)
                            .VAlign(VerticalAlignment.Center)
                            .Automation(new()
                            {
                                Name = Resources.ContentRefresh,
                                AutomationId = "content.catalog.refresh"
                            })
                            .Cell(2, 0),
                    ])
                    .ColumnSpacing(12f))
                .Padding(20f, 12f)
                .BorderBrush(LauncherTheme.Edge)
                .BorderThickness(0f, 0f, 0f, 1f)
                .Cell(0, 0),
            Border(Column([
                    new RodelCatalogFilterBar(this, LauncherMaterials.SegmentedMaterial),
                ]))
                .Padding(20f, 10f)
                .BorderBrush(LauncherTheme.Edge)
                .BorderThickness(0f, 0f, 0f, 1f)
                .Visible(Catalog is { Incompatibility: null } && AllCount > 0)
                .Cell(0, 1),
            Border(Row([
                    LauncherIcons.Line("warning", 16f, LauncherTheme.Error).VAlign(VerticalAlignment.Center),
                    Text(string.Format(Resources.ContentBundledReadFailed, Error))
                        .FontSize(12f).Foreground(LauncherTheme.Error)
                        .Wrap()
                        .Weight(1f)
                        .VAlign(VerticalAlignment.Center),
                ])
                    .Spacing(8f))
                .Padding(20f, 8f)
                .BorderBrush(LauncherTheme.Edge)
                .BorderThickness(0f, 0f, 0f, 1f)
                .Visible(Catalog is not null && Error.Length > 0)
                .Cell(0, 2),
            Overlay([
                ScrollView(ItemsRepeater(Cards, static card => card.Id, static card => card, new StackLayout { Spacing = 10f })
                        .KeyboardNavigation())
                    .Padding(20f, 14f)
                    .Automation(new()
                    {
                        Name = Resources.ContentBundledMods,
                        AutomationId = "content.catalog.list"
                    })
                    .Visible(ShowItems),
                Grid(
                    [GridLength.Star()],
                    [GridLength.Star(), GridLength.Auto, GridLength.Star()],
                    [
                        Column([
                            ProgressBar().Indeterminate().Thickness(3f).Width(160f).HAlign(HorizontalAlignment.Center),
                            Text(Resources.ContentBundledLoading)
                                .FontSize(13f).Foreground(LauncherTheme.Muted)
                                .Align(TextAlignment.Center),
                        ])
                            .Spacing(12f)
                            .HAlign(HorizontalAlignment.Center)
                            .Cell(0, 1),
                    ])
                    .Visible(ShowInitialLoading),
                Grid(
                    [GridLength.Star()],
                    [GridLength.Star(), GridLength.Auto, GridLength.Star()],
                    [
                        Column([
                            LauncherIcons.Line("warning", 28f, LauncherTheme.Error).HAlign(HorizontalAlignment.Center),
                            Text(string.Format(Resources.ContentBundledReadFailed, Error))
                                .FontSize(13f).Foreground(LauncherTheme.Error)
                                .Wrap()
                                .Align(TextAlignment.Center)
                                .MaxWidth(480f),
                            LauncherControls.OutlineCommand(Resources.ContentCatalogRetry, _page.RefreshCatalog)
                                .MinHeight(36f)
                                .HAlign(HorizontalAlignment.Center)
                                .Automation(new()
                                {
                                    Name = Resources.ContentCatalogRetry,
                                    AutomationId = "content.catalog.retry"
                                }),
                        ])
                            .Spacing(12f)
                            .HAlign(HorizontalAlignment.Center)
                            .Padding(24f)
                            .Cell(0, 1),
                    ])
                    .Visible(ShowErrorOnly),
                Grid(
                    [GridLength.Star()],
                    [GridLength.Star(), GridLength.Auto, GridLength.Star()],
                    [
                        Border(Text(string.Format(Resources.ContentBundledIncompatible, string.Join(" · ", Catalog?.RuntimeTargets ?? [])))
                                .FontSize(13f).Foreground(LauncherTheme.Muted)
                                .Wrap()
                                .Align(TextAlignment.Center)
                                .MaxWidth(560f))
                            .Padding(24f)
                            .HAlign(HorizontalAlignment.Center)
                            .Cell(0, 1),
                    ])
                    .Visible(ShowIncompatible),
                Grid(
                    [GridLength.Star()],
                    [GridLength.Star(), GridLength.Auto, GridLength.Star()],
                    [
                        Border(Text(Resources.ContentCatalogEmptyFilter)
                                .FontSize(13f).Foreground(LauncherTheme.Muted)
                                .Wrap()
                                .Align(TextAlignment.Center))
                            .Padding(24f)
                            .HAlign(HorizontalAlignment.Center)
                            .Cell(0, 1),
                    ])
                    .Visible(ShowEmptyFilter),
            ])
                .Cell(0, 3),
            Border(Grid(
                    [GridLength.Star(), GridLength.Auto],
                    [GridLength.Auto],
                    [
                        Column([
                            Text(Selected.Length > 0
                                    ? string.Format(Resources.ContentCatalogSelectedSummary, Selected.Length, AppImageCache.FormatSize(SelectedDownloadBytes))
                                    : Resources.ContentBundledDependencies)
                                .FontSize(12f)
                                .FontWeight(Selected.Length > 0 ? 600 : 400)
                                .Foreground(Selected.Length > 0 ? LauncherTheme.Ink : LauncherTheme.Muted)
                                .Wrap(),
                            Text(AutoDependenciesSummary)
                                .FontSize(11f).Foreground(LauncherTheme.Muted)
                                .Wrap()
                                .Visible(AutoDependenciesSummary.Length > 0),
                        ])
                            .Spacing(4f)
                            .VAlign(VerticalAlignment.Center)
                            .Cell(0, 0),
                        LauncherControls.Command(Resources.ContentBundledInstall, () => InstallSelected())
                            .Style(LauncherButtons.DialogPrimary)
                            .MinHeight(38f)
                            .Enabled(Selected.Length > 0 && CanInteract)
                            .VAlign(VerticalAlignment.Center)
                            .Automation(new()
                            {
                                Name = Resources.ContentBundledInstall,
                                AutomationId = "content.catalog.install"
                            })
                            .Cell(1, 0),
                    ])
                    .ColumnSpacing(16f))
                .Padding(20f, 12f)
                .BorderBrush(LauncherTheme.Edge)
                .BorderThickness(0f, 1f, 0f, 0f)
                .Cell(0, 4),
        ]);
}

[View]
internal readonly partial record struct RodelCatalogFilterBar(
    RodelCatalogPanel Panel,
    LauncherSegmentedMaterial Material)
{
    public Ui Body => Column([
        LauncherControls.Segmented(new RodelCatalogFilters(Panel), Material)
            .HAlign(HorizontalAlignment.Stretch),
    ]);
}

internal sealed partial class RodelCatalogFilters : Control
{
    internal RodelCatalogFilters(RodelCatalogPanel panel)
    {
        Panel = panel;
    }

    private partial RodelCatalogPanel Panel { get; set; }

    protected override void ReconcileFrom(Control source)
    {
        if (source is RodelCatalogFilters other)
            Panel = other.Panel;
    }

    private Ui Body => Segmented(Panel.FilterSegments)
        .SelectedIndex((int)Panel.Filter)
        .OnSelectionChanged(index => Panel.ChooseFilter(index))
        .Style(LauncherStyles.Segmented)
        .Enabled(Panel.FilterEnabled)
        .MinHeight(36f)
        .HAlign(HorizontalAlignment.Stretch)
        .Automation(new()
        {
            Name = Resources.ContentBundledMods,
            AutomationId = "content.catalog.filter"
        });
}

[View]
internal readonly partial record struct RodelCatalogCard(
    LauncherAppearance Theme,
    string Id,
    string Name,
    string Description,
    string KindLabel,
    string Version,
    string SizeText,
    string License,
    string? IconUrl,
    string Status,
    string DependenciesText,
    bool Selected,
    bool Installed,
    bool UpdateAvailable,
    bool Enabled,
    Action Toggle)
{
    internal Color TitleInk => Selected && !Installed ? Theme.SelectionForeground : Theme.Ink;
    internal Color BodyInk => Selected && !Installed ? Theme.SelectionForeground : Theme.Muted;
    internal Color StatusInk => Installed
        ? Theme.SuccessForeground
        : UpdateAvailable
        ? (Selected ? Theme.SelectionForeground : Theme.Warning)
        : BodyInk;

    public Ui Body => Sprout.Markup.CheckBox(
        Border(Grid(
                [GridLength.Pixels(42f), GridLength.Star(), GridLength.Auto],
                [GridLength.Auto],
                [
                    new ContentRemoteIconView(IconUrl, Resources.ContentIconUnavailable, Theme.Muted, Theme.Edge)
                        .VAlign(VerticalAlignment.Top)
                        .Cell(0, 0),
                    Column([
                        Row([
                            Text(Name)
                                .FontSize(14f).FontWeight(600).Foreground(TitleInk),
                            Text(KindLabel)
                                .FontSize(11f).Foreground(BodyInk)
                                .VAlign(VerticalAlignment.Center),
                            Text(Version)
                                .FontSize(11f).Foreground(BodyInk)
                                .VAlign(VerticalAlignment.Center),
                            Text(SizeText)
                                .FontSize(11f).Foreground(BodyInk)
                                .VAlign(VerticalAlignment.Center),
                            Text(License)
                                .FontSize(11f).Foreground(BodyInk)
                                .Visible(License.Length > 0)
                                .VAlign(VerticalAlignment.Center),
                        ])
                            .Spacing(10f),
                        Text(Description)
                            .FontSize(12f).Foreground(BodyInk)
                            .Wrap(),
                        Text(DependenciesText)
                            .FontSize(11f).Foreground(BodyInk)
                            .Wrap()
                            .Visible(DependenciesText.Length > 0),
                    ])
                        .Spacing(5f)
                        .Cell(1, 0),
                    Row([
                        Text(Status)
                            .FontSize(11f)
                            .FontWeight(Installed || UpdateAvailable ? 600 : 400)
                            .Foreground(StatusInk)
                            .VAlign(VerticalAlignment.Center),
                        new LauncherCheckMark(Theme, Selected)
                            .VAlign(VerticalAlignment.Center),
                    ])
                        .Spacing(12f)
                        .VAlign(VerticalAlignment.Center)
                        .Cell(2, 0),
                ])
                .ColumnSpacing(14f))
            .Padding(14f, 12f)
            .Background(Selected && !Installed ? Theme.SelectionBackground : Theme.ControlBackground)
            .BorderBrush(Theme.Edge)
            .BorderThickness(1f),
        Selected,
        Toggle)
        .Style(Theme.Styles.Checkbox.ContentAlignment(HorizontalAlignment.Stretch, VerticalAlignment.Center))
        .HAlign(HorizontalAlignment.Stretch)
        .Enabled(Enabled)
        .Automation(new()
        {
            Name = Name,
            AutomationId = "content.catalog.item." + Id,
            HelpText = Description
        });
}