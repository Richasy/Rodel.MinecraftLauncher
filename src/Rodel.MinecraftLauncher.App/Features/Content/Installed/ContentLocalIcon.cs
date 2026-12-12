// Copyright (c) Richasy. All rights reserved.

using Sprout;
using Sprout.Graphics;
using Sprout.Reconcile;
using static Sprout.Markup;

namespace Rodel.MinecraftLauncher.App.Features.Content;

[View]
internal readonly partial record struct ContentLocalIcon(ContentItem Item, Color Ink, Color Edge)
{
    /// <summary>Creates an icon reader only for a row realized by the virtualized list.</summary>
    public Ui Body => new ContentLocalIconControl(Item, Ink, Edge);
}

internal sealed partial class ContentLocalIconControl : Control
{
    private readonly record struct IconState(byte[]? Bytes, string? Warning, bool Loading, Color Ink, Color Edge);

    private ContentItem _item;
    private IconState _state;
    private CancellationTokenSource? _read;
    private bool _mounted;

    internal ContentLocalIconControl(ContentItem item, Color ink, Color edge)
    {
        _item = item;
        _state = InitialState(item, ink, edge);
        State = _state;
    }

    private partial IconState State { get; set; }

    private static bool NeedsRead(ContentItem item) =>
        item.IconBytes is null && item.ReadIcon is not null;

    private static IconState InitialState(ContentItem item, Color ink, Color edge) =>
        new(item.IconBytes, item.IconWarning, NeedsRead(item), ink, edge);

    private Ui Body => When(State.Loading,
        new ContentIconLoading(),
        new ContentIconView(
            State.Bytes,
            State.Warning is null ? null : string.Format(Resources.ContentIconWarning, State.Warning),
            Resources.ContentIconUnavailable,
            State.Ink,
            State.Edge));

    protected override IDisposable? OnMounted()
    {
        _mounted = true;
        StartRead();
        return base.OnMounted();
    }

    private void StartRead()
    {
        if (!NeedsRead(_item)) return;
        _read = new();
        _ = ReadAsync(_item.ReadIcon!, _read);
    }

    private async Task ReadAsync(Func<CancellationToken, Task<(byte[]? Bytes, string? Warning)>> source, CancellationTokenSource reading)
    {
        var ct = reading.Token;
        try
        {
            var (bytes, warning) = await Task.Run(() => source(ct), ct);
            if (ct.IsCancellationRequested || !ReferenceEquals(_read, reading)) return;
            _state = _state with
            {
                Bytes = bytes,
                Warning = warning,
                Loading = false
            };
            State = _state;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    /// <inheritdoc/>
    protected override void ReconcileFrom(Control source)
    {
        if (source is not ContentLocalIconControl other) return;
        var changed = _item.Sha1 != other._item.Sha1 || _item.StoredPath != other._item.StoredPath || _item.IconPath != other._item.IconPath
            || (_item.Sha1 is null && _item.ReadIcon != other._item.ReadIcon);
        _item = other._item;
        if (!changed)
        {
            _state = _state with { Ink = other._state.Ink, Edge = other._state.Edge };
            State = _state;
            return;
        }

        _read?.Cancel();
        _read?.Dispose();
        _read = null;
        _state = InitialState(_item, other._state.Ink, other._state.Edge);
        State = _state;
        if (_mounted) StartRead();
    }

    protected override void OnDispose()
    {
        _mounted = false;
        _read?.Cancel();
        _read?.Dispose();
        base.OnDispose();
    }
}