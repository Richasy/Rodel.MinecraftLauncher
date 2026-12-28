// Copyright (c) Richasy. All rights reserved.

extern alias NativeApp;
using Sprout;
using Sprout.Backend.D2D;
using Sprout.Controls;
using Sprout.Graphics;
using Sprout.Layout;
using Sprout.Popups;
using Sprout.Reconcile;
using Sprout.Theming;
using Sprout.Widgets;
using System.Numerics;
using NativeAi = NativeApp::Rodel.MinecraftLauncher.App.Features.Ai;
using NativeTheme = NativeApp::Rodel.MinecraftLauncher.App.Theming;

namespace Rodel.MinecraftLauncher.App.Tests;

/// <summary>Verifies modal dialog chrome and shrinking scroll bodies never overflow their presenter frame across window resizes.</summary>
[TestClass]
public sealed class DialogResizeLayoutTests
{
    /// <summary>Modal popup chrome must not inherit WinUI's 758 epx flyout height cap or 600 epx width cap.</summary>
    [TestMethod]
    [DataRow(ThemeMode.Dark)]
    [DataRow(ThemeMode.Light)]
    [DataRow(ThemeMode.HighContrast)]
    public void ErrorPopupChrome_LeavesWidthAndHeightUnconstrainedForDialogs(ThemeMode mode)
    {
        var dark = mode == ThemeMode.Dark;
        var colors = Theme.Resolve().Colors;
        var appearance = new NativeTheme.LauncherAppearance(colors, mode);
        var chrome = appearance.Menus.ErrorPopup.ApplyTo(PopupChrome.Flyout(colors, dark));
        Assert.AreEqual(0f, chrome.MaxWidth, "Modal dialog chrome must not cap wider dialogs at FlyoutThemeMaxWidth.");
        Assert.AreEqual(0f, chrome.MaxHeight, "Modal dialog chrome must not cap maximized dialogs at FlyoutThemeMaxHeight (758 epx).");
    }

    /// <summary>A tall modal dialog hosted in the real PopupLayerWidget + ErrorPopup BorderWidget must stay contained when resized from normal to maximized, shrunk short, or enlarged text scale.</summary>
    [TestMethod]
    [DataRow(1f)]
    [DataRow(2.25f)]
    public void DialogFrame_TallContentStaysWithinPresenterAcrossWindowResizes(float textScale)
    {
        var colors = Theme.Resolve().Colors;
        var appearance = new NativeTheme.LauncherAppearance(colors, ThemeMode.Dark);
        var chrome = appearance.Menus.ErrorPopup.ApplyTo(PopupChrome.Flyout(colors, dark: true));

        var backend = new D2DBackend();
        using var device = backend.CreateDevice(new RenderDeviceOptions(PreferSoftware: true));
        var measurer = backend.CreateTextMeasurer(device);
        try
        {
            var context = new LayoutContext(measurer, textScaleFactor: textScale, defaultFontFamily: "Microsoft YaHei UI");
            Size[] sizes =
            [
                new(1281f, 800f),   // Original window (~1602x1001 @ 125% DPI)
                new(2048f, 1104f),  // Maximized window (~2560x1380 @ 125% DPI, Issue #22)
                new(900f, 520f),    // Shrunk short window
                new(420f, 360f),    // Narrow + very short window (must clamp 544f preferred width automatically)
            ];

            // Live single-instance resize hosted exactly like ModalPopup.Show: PopupLayerWidget(edgeInset: 24f)
            // + SizeForWidth(offered => min(544f, offered)) with zero Window.SizeChanged / Viewport rebuilds.
            var liveRows = new PoolingItemFactory<int, IView>(
                [.. Enumerable.Range(1, 40)],
                static index => index,
                static index => Markup.Text($"Instance pack entry #{index} - Minecraft 1.21.1 NeoForge").FontSize(13f).Wrap(),
                autoProject: true);
            using var liveContent = new ItemsRepeater(liveRows, new StackLayout { EstimatedItemExtent = 28f, Spacing = 8f });
            var liveView = new NativeAi.AiDialogFrame(
                appearance,
                new NativeAi.AiDialogAppearance(
                    appearance.Materials.Acrylic,
                    appearance.Ink,
                    appearance.Edge,
                    appearance.Buttons.DialogPrimary,
                    appearance.Buttons.DialogSecondary),
                "Import Existing Instance",
                liveContent,
                static () => { },
                "Import",
                static () => { },
                true,
                0f);

            const float edgeInset = 24f;
            const float preferredWidth = 544f;
            WithView(liveView, render =>
            {
                render.SizeForWidth = offered => new Size(MathF.Min(preferredWidth, offered), 0f);
                var presenterBorder = CreatePresenterBorder(render, chrome);
                var layer = new PopupLayerWidget();
                layer.AddPopup(presenterBorder, default, PopupPlacement.Full, 0f, edgeInset: edgeInset);
                try
                {
                    foreach (var viewport in sizes)
                    {
                        AssertContainedAtViewport(layer, presenterBorder, viewport, edgeInset, preferredWidth, context, textScale);
                        if (viewport.Height >= 1104f)
                        {
                            Assert.IsGreaterThan(PopupChrome.FlyoutThemeMaxHeight, presenterBorder.Bounds.Height,
                                "Maximized dialog frame must grow past WinUI's 758 epx flyout cap to wrap its content.");
                        }
                    }
                }
                finally
                {
                    presenterBorder.SetChild(null);
                    render.SizeForWidth = null;
                }
            });
        }
        finally
        {
            (measurer as IDisposable)?.Dispose();
        }
    }

    private static void AssertContainedAtViewport(
        PopupLayerWidget layer,
        BorderWidget presenterBorder,
        Size viewport,
        float edgeInset,
        float preferredWidth,
        LayoutContext context,
        float textScale)
    {
        var client = Rect.FromXywh(0f, 0f, viewport.Width, viewport.Height);
        layer.Measure(BoxConstraints.Tight(viewport), context);
        layer.Arrange(client);

        var outer = presenterBorder.Bounds;
        var maxAllowedHeight = viewport.Height - (edgeInset * 2f);
        var maxAllowedWidth = MathF.Min(preferredWidth + 2f, viewport.Width - (edgeInset * 2f));
        Assert.IsLessThanOrEqualTo(maxAllowedHeight + .5f, outer.Height, $"Dialog frame must keep {edgeInset} epx vertical inset at {viewport}.");
        Assert.IsLessThanOrEqualTo(maxAllowedWidth + .5f, outer.Width, $"Dialog frame must clamp width to {maxAllowedWidth} at {viewport}.");

        var scroll = Descendants(presenterBorder).OfType<ScrollViewport>().Single();
        Assert.IsGreaterThan(0f, scroll.Bounds.Height, $"ScrollViewport must remain positively sized at viewport {viewport}.");
        Assert.IsLessThanOrEqualTo(outer.Bottom + .5f, scroll.Bounds.Bottom,
            $"ScrollViewport ({scroll.Bounds}) overflowed presenter ({outer}) at viewport {viewport}.");
        Assert.IsGreaterThan(scroll.Bounds.Height, scroll.ContentSize.Height,
            $"Tall dialog content must scroll inside viewport {viewport} instead of expanding past the frame.");

        var title = DirectAndChromeDescendants(presenterBorder).OfType<TextWidget>()
            .Single(text => text.Text == "Import Existing Instance");
        var footerButtons = DirectAndChromeDescendants(presenterBorder).OfType<TextWidget>()
            .Where(text => text.Text == "Import")
            .ToArray();
        Assert.HasCount(1, footerButtons, $"Footer primary action must remain visible at viewport {viewport}.");
        var footerAction = footerButtons[0];
        Assert.IsGreaterThan(0f, title.Bounds.Height, "Header title must have positive height.");
        Assert.IsGreaterThan(0f, footerAction.Bounds.Height, "Footer button must have positive height.");
        Assert.IsLessThanOrEqualTo(scroll.Bounds.Top + .5f, title.Bounds.Bottom, "Header must stay above scroll body.");
        Assert.IsLessThanOrEqualTo(footerAction.Bounds.Top + .5f, scroll.Bounds.Bottom, "Scroll body must stay above footer.");
        Assert.IsLessThanOrEqualTo(outer.Bottom + .5f, footerAction.Bounds.Bottom, "Footer must stay inside dialog frame.");

        // Scroll to the bottom and confirm the final item is reachable inside the scrollable content extent.
        scroll.SetScrollOffset(new Vector2(0f, scroll.MaxScrollOffset.Y));
        layer.Measure(BoxConstraints.Tight(viewport), context);
        layer.Arrange(client);
        Assert.IsGreaterThan(0f, scroll.MaxScrollOffset.Y, "Tall dialog must have a positive vertical scroll range.");
        Assert.AreEqual(scroll.MaxScrollOffset.Y, scroll.ScrollOffset.Y, .5f, "Scrolling to the bottom must reach MaxScrollOffset.");

        // Header, scroll viewport, scrollbar, and footer (everything outside ScrollViewport's clipped content)
        // must remain strictly within the presenter border's painted rectangle.
        foreach (var child in DirectAndChromeDescendants(presenterBorder))
        {
            if (child.Visibility == Visibility.Collapsed || child.Bounds.Width <= 0f || child.Bounds.Height <= 0f)
                continue;
            Assert.IsTrue(
                child.Bounds.Left >= outer.Left - .5f
                && child.Bounds.Top >= outer.Top - .5f
                && child.Bounds.Right <= outer.Right + .5f
                && child.Bounds.Bottom <= outer.Bottom + .5f,
                $"Widget {child.GetType().Name} ({child.Bounds}) overflowed dialog frame ({outer}) at viewport {viewport} (textScale={textScale}).");
        }
    }

    /// <summary>Short dialog content must keep its natural height instead of stretching to the viewport height cap.</summary>
    [TestMethod]
    public void DialogFrame_ShortContentHugsNaturalHeight()
    {
        var colors = Theme.Resolve().Colors;
        var appearance = new NativeTheme.LauncherAppearance(colors, ThemeMode.Dark);
        var chrome = appearance.Menus.ErrorPopup.ApplyTo(PopupChrome.Flyout(colors, dark: true));

        var rows = new PoolingItemFactory<int, IView>(
            [1, 2],
            static index => index,
            static index => Markup.Text($"Short entry #{index}").FontSize(13f).Wrap(),
            autoProject: true);
        using var shortContent = new ItemsRepeater(rows, new StackLayout { EstimatedItemExtent = 28f, Spacing = 8f });

        var backend = new D2DBackend();
        using var device = backend.CreateDevice(new RenderDeviceOptions(PreferSoftware: true));
        var measurer = backend.CreateTextMeasurer(device);
        try
        {
            var context = new LayoutContext(measurer, textScaleFactor: 1f, defaultFontFamily: "Microsoft YaHei UI");
            var viewport = new Size(2048f, 1104f);
            var view = new NativeAi.AiDialogFrame(
                appearance,
                new NativeAi.AiDialogAppearance(
                    appearance.Materials.Acrylic,
                    appearance.Ink,
                    appearance.Edge,
                    appearance.Buttons.DialogPrimary,
                    appearance.Buttons.DialogSecondary),
                "Rename",
                shortContent,
                static () => { },
                "Save",
                static () => { },
                true,
                Math.Max(0f, viewport.Height - 48f));
            WithView(view, render =>
            {
                var presenterBorder = CreatePresenterBorder(render, chrome);
                var layer = new PopupLayerWidget();
                layer.AddPopup(presenterBorder, default, PopupPlacement.Full, 0f);
                layer.Measure(BoxConstraints.Tight(viewport), context);
                layer.Arrange(Rect.FromXywh(0f, 0f, viewport.Width, viewport.Height));

                Assert.IsLessThan(400f, presenterBorder.Bounds.Height,
                    $"Short dialog stretched to {presenterBorder.Bounds.Height} epx instead of hugging its content.");
                presenterBorder.SetChild(null);
            });
        }
        finally
        {
            (measurer as IDisposable)?.Dispose();
        }
    }

    private static void WithView<TView>(TView view, Action<Widget> check) where TView : IView
    {
        var factory = new PoolingItemFactory<int, TView>([0], _ => view, autoProject: true);
        var item = factory.Realize(0, ElementId.Of(1));
        try { check(item.Render); }
        finally { factory.Recycle(0, item); }
    }

    private static BorderWidget CreatePresenterBorder(Widget content, PopupChrome chrome)
    {
        var border = new BorderWidget();
        border.Add(content);
        border.SetBorderThickness(chrome.BorderThickness);
        border.SetCornerRadius(chrome.CornerRadius);
        border.SetPadding(chrome.Padding);
        border.SetLayoutProps(border.IntrinsicLayoutProps with
        {
            MinWidth = chrome.MinWidth,
            MaxWidth = chrome.MaxWidth,
            MinHeight = chrome.MinHeight,
            MaxHeight = chrome.MaxHeight,
        });
        return border;
    }

    private static IEnumerable<Widget> Descendants(Widget root)
    {
        yield return root;
        var children = new List<Widget>();
        root.VisitChildren(children.Add);
        foreach (var child in children)
        {
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static IEnumerable<Widget> DirectAndChromeDescendants(Widget root)
    {
        yield return root;
        if (root is ScrollViewport)
            yield break;
        var children = new List<Widget>();
        root.VisitChildren(children.Add);
        foreach (var child in children)
        {
            foreach (var descendant in DirectAndChromeDescendants(child))
                yield return descendant;
        }
    }
}