// Copyright (c) Richasy. All rights reserved.

using Rodel.MinecraftLauncher.App.Theming;
using Sprout;
using Sprout.Graphics;
using Sprout.Popups;
using Sprout.Semantics;
using Sprout.Styling;
using System.Runtime.CompilerServices;

namespace Rodel.MinecraftLauncher.App.Controls;

/// <summary>Declarative host options for a centered application-modal dialog.</summary>
internal sealed record ModalPopupOptions
{
    /// <summary>Preferred dialog width in epx; clamped automatically by the popup host when the window is narrower.</summary>
    public required float PreferredWidth { get; init; }

    /// <summary>Optional maximum dialog height in epx; non-positive uses the full viewport minus <see cref="EdgeInset"/>.</summary>
    public float MaxHeight { get; init; }

    /// <summary>Margin kept between the modal surface and every window edge during layout and live resizes.</summary>
    public float EdgeInset { get; init; } = 24f;

    /// <summary>Whether outside clicks are blocked by a modal backdrop; defaults to <see langword="true"/>.</summary>
    public bool Modal { get; init; } = true;

    /// <summary>Whether clicking outside the popup dismisses it; defaults to <see langword="false"/>.</summary>
    public bool LightDismiss { get; init; }

    /// <summary>Popup entrance/exit transition; defaults to <see cref="PopupTransition.ScaleFade"/>.</summary>
    public PopupTransition Transition { get; init; } = PopupTransition.ScaleFade;

    /// <summary>Accessible identity applied to the modal popup landmark.</summary>
    public AutomationInfo Automation { get; init; }

    /// <summary>Optional close veto returning <see langword="true"/> to cancel dismissal.</summary>
    public Func<bool>? OnClosing { get; init; }

    /// <summary>Optional flyout chrome override; defaults to <see cref="LauncherMenuStyles.ErrorPopup"/>.</summary>
    public Func<LauncherAppearance, FlyoutStyle>? Style { get; init; }

    /// <summary>Optional callback invoked after the modal closes and releases the window slot.</summary>
    public Action? Closed { get; init; }

    /// <summary>Optional callback invoked immediately after the modal opens.</summary>
    public Action? Opened { get; init; }
}

/// <summary>One application modal per window; child menus remain owned by the active popup.</summary>
internal static class ModalPopup
{
    private sealed class State
    {
        internal Flyout? Current;
        internal PopupHandle? CurrentHandle;
    }

    private static readonly ConditionalWeakTable<Window, State> Windows = [];

    internal static bool IsOpen(Window window)
    {
        var state = Windows.GetValue(window, static _ => new State());
        return state.Current?.IsOpen == true || state.CurrentHandle?.IsOpen == true;
    }

    /// <summary>Shows a centered modal dialog whose window margins and width clamping are owned by the popup host.</summary>
    internal static PopupHandle? Show(Window window, Func<Action, Control> content, ModalPopupOptions options)
    {
        var state = Windows.GetValue(window, static _ => new State());
        if (state.Current?.IsOpen == true || state.CurrentHandle?.IsOpen == true)
            return null;

        PopupHandle? handle = null;
        void Close() => handle?.Close();

        PopupChrome ChromeFactory()
        {
            var theme = window.Theme;
            var appearance = new LauncherAppearance(theme.Colors, theme.Mode);
            var style = options.Style is { } resolve ? resolve(appearance) : appearance.Menus.ErrorPopup;
            return style.ApplyTo(PopupChrome.Flyout(theme));
        }

        var control = content(Close);
        if (options.PreferredWidth > 0f)
            control.SizeForWidth(offered => new Size(MathF.Min(options.PreferredWidth, offered), 0f));
        if (options.MaxHeight > 0f)
            control.LayoutBox(maxHeight: options.MaxHeight);

        try
        {
            handle = window.Popups.Open(
                control,
                anchor: default,
                placement: PopupPlacement.Full,
                isLightDismissEnabled: options.LightDismiss,
                gap: 0f,
                chrome: ChromeFactory(),
                windowed: PopupWindowedMode.InWindow,
                onClosing: options.OnClosing,
                takeFocus: true,
                automation: new PopupAutomation(SemanticsRole.Pane, options.Automation),
                transition: options.Transition,
                dismissExisting: true,
                chromeFactory: ChromeFactory,
                modal: options.Modal,
                edgeInset: options.EdgeInset);
        }
        catch
        {
            control.Dispose();
            throw;
        }

        if (!handle.IsOpen)
            return null;

        state.CurrentHandle = handle;
        handle.Closed += Release;
        options.Opened?.Invoke();
        return handle;

        void Release()
        {
            handle.Closed -= Release;
            if (ReferenceEquals(state.CurrentHandle, handle))
                state.CurrentHandle = null;
            options.Closed?.Invoke();
        }
    }

    internal static bool TryShow(Window window, Flyout popup)
    {
        var state = Windows.GetValue(window, static _ => new State());
        if (state.Current?.IsOpen == true || state.CurrentHandle?.IsOpen == true)
            return false;
        state.Current = popup;
        popup.Closed += Release;
        try
        {
            var size = window.ClientSize;
            popup.ShowAt(window, new Point(size.Width * .5f, size.Height * .5f));
        }
        catch
        {
            if (!popup.IsOpen)
                Release();
            throw;
        }

        return true;

        void Release()
        {
            popup.Closed -= Release;
            // A closed content factory can still retain full-resolution images or other draft data.
            if (ReferenceEquals(state.Current, popup))
                state.Current = null;
        }
    }
}