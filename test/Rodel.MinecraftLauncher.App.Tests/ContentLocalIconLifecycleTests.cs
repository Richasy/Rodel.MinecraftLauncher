// Copyright (c) Richasy. All rights reserved.

extern alias NativeApp;
using Sprout.Controls;
using Sprout.Graphics;
using Sprout.Widgets;
using NativeContent = NativeApp::Rodel.MinecraftLauncher.App.Features.Content;

namespace Rodel.MinecraftLauncher.App.Tests;

/// <summary>Protects local content icon mounting and reconciliation from layout-time reactive invalidations.</summary>
[TestClass]
public sealed class ContentLocalIconLifecycleTests
{
    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2dIAAAAASUVORK5CYII=");

    /// <summary>
    /// Review: virtualized list realization mounts ContentLocalIcon during layout; flipping Loading from false to true
    /// inside OnMounted invalidates the window mid-pass and can prevent synchronous layout convergence while scrolling.
    /// Realizing through the real PoolingItemFactory and completing a controlled read verifies zero mount-time
    /// invalidations and one atomic invalidation when Bytes, Warning and Loading commit together.
    /// </summary>
    [TestMethod]
    public void Realize_WithDeferredIconRead_DoesNotInvalidateDuringMountAndCommitsAtomically() => UiContext.Run(async () =>
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource<(byte[]? Bytes, string? Warning)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var item = new NativeContent.ContentItem("example.jar", "Example Mod", "1.0.0", true, false)
        {
            Key = "mod-0",
            Sha1 = "sha1-0",
            StoredPath = "mods/example.jar",
            IconPath = "icon.png",
            ReadIcon = ct =>
            {
                started.TrySetResult();
                return pending.Task.WaitAsync(ct);
            }
        };

        var invalidations = 0;
        var completedInvalidation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new PoolingItemFactory<NativeContent.ContentItem, NativeContent.ContentLocalIcon>(
            [item],
            static _ => 0,
            static entry => new NativeContent.ContentLocalIcon(entry, new Color(160, 160, 160, 255), new Color(80, 80, 80, 255)),
            autoProject: true);
        factory.SetItemInvalidationSink(() =>
        {
            invalidations++;
            completedInvalidation.TrySetResult();
        });

        var realized = factory.Realize(0, ElementId.Of(1));
        try
        {
            Assert.AreEqual(0, invalidations, "Mounting a virtualized row with a deferred icon read must not invalidate layout.");
            Assert.IsTrue(Descendants(realized.Render).OfType<ShimmerWidget>().Any(),
                "The initial mount must render the loading placeholder directly instead of building and immediately replacing the fallback icon.");
            Assert.IsFalse(Descendants(realized.Render).OfType<AsyncImageContentWidget>().Any(),
                "Before the read completes, ContentLocalIcon must stay on ContentIconLoading rather than mounting ContentLoadedIcon.");
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);

            pending.SetResult((TinyPng, null));
            await completedInvalidation.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);

            Assert.AreEqual(1, invalidations, "Committing Bytes, Warning and Loading after an icon read must settle in one reactive batch.");
            Assert.IsTrue(Descendants(realized.Render).OfType<AsyncImageContentWidget>().Any());
        }
        finally
        {
            pending.TrySetCanceled(TestContext.CancellationToken);
            factory.Recycle(0, realized);
            await Task.Yield();
        }
    });

    /// <summary>
    /// Review: when a deferred icon read finishes without image bytes (for example with a recoverable warning),
    /// ContentLocalIcon must clear Loading and switch from ContentIconLoading to ContentFallbackIcon in a single update.
    /// </summary>
    [TestMethod]
    public void Realize_WhenDeferredReadReturnsNoBytes_TransitionsToFallbackInOneInvalidation() => UiContext.Run(async () =>
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource<(byte[]? Bytes, string? Warning)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var item = new NativeContent.ContentItem("broken.jar", "Broken Icon Mod", "1.0.0", true, false)
        {
            Key = "mod-broken",
            Sha1 = "sha1-broken",
            StoredPath = "mods/broken.jar",
            IconPath = "icon.png",
            ReadIcon = ct =>
            {
                started.TrySetResult();
                return pending.Task.WaitAsync(ct);
            }
        };

        var invalidations = 0;
        var completedInvalidation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var control = new NativeContent.ContentLocalIconControl(item, new Color(160, 160, 160, 255), new Color(80, 80, 80, 255));
        control.SetInvalidationSink(() =>
        {
            invalidations++;
            completedInvalidation.TrySetResult();
        });
        control.Mount();
        try
        {
            Assert.AreEqual(0, invalidations);
            Assert.IsTrue(Descendants(control.Render).OfType<ShimmerWidget>().Any());
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);

            pending.SetResult((null, "corrupt"));
            await completedInvalidation.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);

            Assert.AreEqual(1, invalidations, "Committing Warning and Loading=false must invalidate once.");
            Assert.IsFalse(Descendants(control.Render).OfType<ShimmerWidget>().Any());
            Assert.IsFalse(Descendants(control.Render).OfType<AsyncImageContentWidget>().Any());
        }
        finally
        {
            pending.TrySetCanceled(TestContext.CancellationToken);
            control.Dispose();
            await Task.Yield();
        }
    });

    /// <summary>
    /// Review: reconciling a live icon control to a different item must cancel the obsolete read and update all icon
    /// state atomically instead of toggling Loading false-then-true across unbatched signal writes.
    /// </summary>
    [TestMethod]
    public void Reconcile_ToDifferentDeferredItem_CancelsPreviousReadWithoutTogglingLoading() => UiContext.Run(async () =>
    {
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstPending = new TaskCompletionSource<(byte[]? Bytes, string? Warning)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondPending = new TaskCompletionSource<(byte[]? Bytes, string? Warning)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ink = new Color(160, 160, 160, 255);
        var edge = new Color(80, 80, 80, 255);

        var first = new NativeContent.ContentItem("first.jar", "First", "1.0.0", true, false)
        {
            Key = "first",
            Sha1 = "sha1-first",
            StoredPath = "mods/first.jar",
            IconPath = "icon.png",
            ReadIcon = async ct =>
            {
                firstStarted.TrySetResult();
                using var registration = ct.Register(() => firstCanceled.TrySetResult());
                return await firstPending.Task.WaitAsync(ct);
            }
        };
        var second = new NativeContent.ContentItem("second.jar", "Second", "1.0.0", true, false)
        {
            Key = "second",
            Sha1 = "sha1-second",
            StoredPath = "mods/second.jar",
            IconPath = "icon.png",
            ReadIcon = ct =>
            {
                secondStarted.TrySetResult();
                return secondPending.Task.WaitAsync(ct);
            }
        };

        var invalidations = 0;
        var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var control = new NativeContent.ContentLocalIconControl(first, ink, edge);
        control.SetInvalidationSink(() =>
        {
            invalidations++;
            settled.TrySetResult();
        });
        control.Mount();
        try
        {
            Assert.AreEqual(0, invalidations);
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);

            using var replacement = new NativeContent.ContentLocalIconControl(second, ink, edge);
            control.ReconcileFrom(replacement);

            Assert.AreEqual(0, invalidations, "Switching from one loading item to another with unchanged colors must not bounce Loading.");
            await firstCanceled.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);
            await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);

            secondPending.SetResult((TinyPng, null));
            await settled.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);

            Assert.AreEqual(1, invalidations, "Completing the replacement item's read must invalidate once.");
            Assert.IsTrue(Descendants(control.Render).OfType<AsyncImageContentWidget>().Any());
        }
        finally
        {
            firstPending.TrySetCanceled(TestContext.CancellationToken);
            secondPending.TrySetCanceled(TestContext.CancellationToken);
            control.Dispose();
            await Task.Yield();
        }
    });

    /// <summary>
    /// Review: items without a deferred icon reader must mount directly into the fallback presentation without
    /// showing a shimmer or requesting an extra layout pass.
    /// </summary>
    [TestMethod]
    public void Realize_WithoutIconReader_RendersFallbackWithoutMountInvalidation()
    {
        var item = new NativeContent.ContentItem("plain.jar", "Plain Mod", "1.0.0", true, false)
        {
            Key = "plain",
            Sha1 = "sha1-plain",
            StoredPath = "mods/plain.jar"
        };
        var invalidations = 0;
        using var control = new NativeContent.ContentLocalIconControl(item, new Color(160, 160, 160, 255), new Color(80, 80, 80, 255));
        control.SetInvalidationSink(() => invalidations++);
        control.Mount();

        Assert.AreEqual(0, invalidations);
        Assert.IsFalse(Descendants(control.Render).OfType<ShimmerWidget>().Any());
        Assert.IsFalse(Descendants(control.Render).OfType<AsyncImageContentWidget>().Any());
    }

    /// <summary>
    /// Review: iconless mods have no default pack icon to read, so skipping ReadIcon avoids mounting a transient
    /// shimmer and scheduling a no-op background read while keeping default pack.png reads for resource and shader packs.
    /// </summary>
    [TestMethod]
    public void CanReadLocal_SkipsIconlessModsAndAllowsPackDefaults()
    {
        var withoutIcon = new NativeContent.ContentItem("plain.jar", "Plain Mod", "1.0.0", true, false);
        var withIcon = withoutIcon with { IconPath = "icon.png" };

        Assert.IsFalse(NativeContent.ContentIconReader.CanReadLocal(withoutIcon, NativeContent.ContentKind.Mods));
        Assert.IsTrue(NativeContent.ContentIconReader.CanReadLocal(withIcon, NativeContent.ContentKind.Mods));
        Assert.IsTrue(NativeContent.ContentIconReader.CanReadLocal(withoutIcon, NativeContent.ContentKind.ResourcePacks));
        Assert.IsTrue(NativeContent.ContentIconReader.CanReadLocal(withoutIcon, NativeContent.ContentKind.Shaders));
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

    /// <summary>Single-threaded synchronization context mirroring DispatcherQueue's non-throwing post-shutdown semantics.</summary>
    private sealed class UiContext : SynchronizationContext
    {
        private readonly object _gate = new();
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();
        private bool _completed;

        public override void Post(SendOrPostCallback callback, object? state)
        {
            lock (_gate)
            {
                if (_completed)
                    return;
                _queue.Enqueue((callback, state));
                Monitor.Pulse(_gate);
            }
        }

        internal static void Run(Func<Task> action)
        {
            var previous = Current;
            var context = new UiContext();
            SetSynchronizationContext(context);
            try
            {
                context.RunCore(action);
            }
            finally
            {
                SetSynchronizationContext(previous);
            }
        }

        private void RunCore(Func<Task> action)
        {
            var task = action();
            _ = task.ContinueWith(_ =>
            {
                lock (_gate)
                {
                    _completed = true;
                    Monitor.PulseAll(_gate);
                }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

            while (true)
            {
                (SendOrPostCallback Callback, object? State) item;
                lock (_gate)
                {
                    while (_queue.Count == 0 && !_completed)
                        Monitor.Wait(_gate);
                    if (_queue.Count == 0)
                        break;
                    item = _queue.Dequeue();
                }

                item.Callback(item.State);
            }

            task.GetAwaiter().GetResult();
        }
    }

    public TestContext TestContext { get; set; }
}