using System.Threading;
using System.Windows.Threading;
using Latch.App.Native;
using Latch.App.Overlay;
using Latch.Core.Layout;
using Latch.Core.Regions;

namespace Latch.App.Services;

/// <summary>
/// Owns all zone highlight overlay windows on a dedicated STA thread (<c>Latch.OverlayThread</c>)
/// so rendering 5120×1440 layered overlays and receiving real-time drag location WinEvents
/// never contend with <see cref="MainWindow"/>'s UI/drag loop.
/// </summary>
public sealed class HighlightService : IDisposable
{
    private readonly MonitorService _monitors;
    private readonly LayoutSession _layouts;
    private readonly ConfigService _config;
    private readonly WindowsThemeService _theme;
    private readonly NativeMethods.WinEventProc _dragLocationProc;

    private readonly Thread _overlayThread;
    private readonly Dispatcher _overlayDispatcher;
    private readonly List<HighlightOverlayWindow> _windows = [];

    private HighlightOverlayWindow? _hoverWindow;
    private HighlightOverlayWindow? _previewWindow;
    private DispatcherTimer? _stationaryShiftTimer;
    private IntPtr _dragLocationHook;
    private Action? _dragSampleCallback;
    private bool _dragSampleRunning;
    private bool _dragSampleAgain;
    private string? _lastHoverKey;
    private string _lastHoverSpanKey = string.Empty;
    private string _lastHoverPlacementKey = string.Empty;
    private string? _previewMonitorKey;
    private string? _previewLayoutName;
    private volatile bool _disposed;

    public HighlightService(
        MonitorService monitors,
        LayoutSession layouts,
        ConfigService config,
        WindowsThemeService theme)
    {
        _monitors = monitors;
        _layouts = layouts;
        _config = config;
        _theme = theme;
        _dragLocationProc = OnDragLocationWinEvent;

        using var ready = new ManualResetEventSlim(false);
        Dispatcher? capturedDispatcher = null;

        _overlayThread = new Thread(() =>
        {
            capturedDispatcher = Dispatcher.CurrentDispatcher;
            _stationaryShiftTimer = new DispatcherTimer(DispatcherPriority.Input, capturedDispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(16),
            };
            _stationaryShiftTimer.Tick += (_, _) => RunDragSample();

            ready.Set();
            Dispatcher.Run();
        })
        {
            Name = "Latch.OverlayThread",
            IsBackground = true,
        };
        _overlayThread.SetApartmentState(ApartmentState.STA);
        _overlayThread.Start();
        ready.Wait();

        _overlayDispatcher = capturedDispatcher!;
    }

    private bool AreAnimationsEnabled =>
        _config.General.AnimateWindowSnap && NativeMethods.AreClientAreaAnimationsEnabled();

    /// <summary>
    /// Posts an action onto the dedicated STA overlay thread. Uses <see cref="DispatcherPriority.Render"/>
    /// by default so pending WPF frame flushes are never starved behind higher-priority <c>Send</c> items.
    /// </summary>
    public void PostOverlayAction(Action action, DispatcherPriority priority = DispatcherPriority.Render)
    {
        if (_disposed || _overlayDispatcher.HasShutdownStarted || _overlayDispatcher.HasShutdownFinished)
        {
            return;
        }

        if (_overlayDispatcher.CheckAccess())
        {
            action();
            return;
        }

        _ = _overlayDispatcher.BeginInvoke(priority, action);
    }

    /// <summary>
    /// Starts real-time drag tracking directly on <c>Latch.OverlayThread</c> via a process/thread-scoped
    /// <c>EVENT_OBJECT_LOCATIONCHANGE</c> WinEvent hook (zero sleep-timer latency on window moves)
    /// paired with a lightweight 16ms timer to catch stationary Shift key presses/releases.
    /// </summary>
    public void StartDragTracking(
        IntPtr draggedRootHwnd,
        MonitorInfoDto? initialMonitor,
        RegionLayout? initialLayout,
        Action sampleCallback)
    {
        PostOverlayAction(() =>
        {
            UnhookDragLocationCore();

            if (initialMonitor is not null && initialLayout is not null)
            {
                PrepareDragHoverCore(initialMonitor, initialLayout);
            }

            _dragSampleCallback = sampleCallback;

            if (draggedRootHwnd != IntPtr.Zero && NativeMethods.IsWindow(draggedRootHwnd))
            {
                var threadId = NativeMethods.GetWindowThreadProcessId(draggedRootHwnd, out var processId);
                if (processId != 0)
                {
                    _dragLocationHook = NativeMethods.SetWinEventHook(
                        NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
                        NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
                        IntPtr.Zero,
                        _dragLocationProc,
                        processId,
                        threadId,
                        NativeMethods.WINEVENT_OUTOFCONTEXT);
                }
            }

            _stationaryShiftTimer?.Start();
            RunDragSample();
        }, DispatcherPriority.Input);
    }

    public void StopDragTracking(bool hideOverlay)
    {
        PostOverlayAction(() =>
        {
            UnhookDragLocationCore();
            if (hideOverlay)
            {
                HideDragHoverCore();
            }
        }, DispatcherPriority.Input);
    }

    public void FlashMonitor(string? monitorKey = null, TimeSpan? duration = null, string? captionOverride = null)
    {
        if (!_config.General.FirstRunCompleted)
        {
            return;
        }

        PostOverlayAction(() =>
        {
            ClearPresetPreviewCore(animate: false);

            var targets = _monitors.GetMonitors();
            if (monitorKey is not null)
            {
                targets = targets.Where(m => m.Key == monitorKey).ToList();
            }
            else
            {
                var cursor = _monitors.FromCursor();
                if (cursor is not null)
                {
                    targets = [cursor];
                }
            }

            var flashFor = duration ?? TimeSpan.FromMilliseconds(1250);
            var animate = AreAnimationsEnabled;
            var gapPx = _config.General.ZoneGapPx;
            foreach (var monitor in targets)
            {
                var layout = _layouts.GetActive(monitor.Key, monitor.WorkArea);
                var caption = captionOverride ?? $"Layout: {layout.Name ?? "Layout"}";
                var window = AcquireWindowCore(monitor.Key);
                window.ShowLayout(
                    monitor.Key,
                    monitor.WorkArea,
                    layout,
                    caption,
                    flashFor,
                    highlightedZoneIndex: -1,
                    gapPx: gapPx,
                    animate: animate,
                    mode: OverlayVisualMode.Flash);
            }
        }, DispatcherPriority.Normal);
    }

    public void FlashLayout(MonitorInfoDto monitor, RegionLayout layout, TimeSpan? duration = null)
    {
        if (!_config.General.FirstRunCompleted)
        {
            return;
        }

        PostOverlayAction(() =>
        {
            ClearPresetPreviewCore(animate: false);

            var window = AcquireWindowCore(monitor.Key);
            window.ShowLayout(
                monitor.Key,
                monitor.WorkArea,
                layout,
                $"Layout: {layout.Name ?? "Layout"}",
                duration ?? TimeSpan.FromMilliseconds(1250),
                highlightedZoneIndex: -1,
                gapPx: _config.General.ZoneGapPx,
                animate: AreAnimationsEnabled,
                mode: OverlayVisualMode.Flash);
        }, DispatcherPriority.Normal);
    }

    public void PreviewPreset(MonitorInfoDto monitor, RegionLayout layout)
    {
        PostOverlayAction(() =>
        {
            // Use IsInteractivelyVisible — animated dismiss leaves IsVisible true at opacity 0.
            if (_previewWindow is { IsInteractivelyVisible: true }
                && string.Equals(_previewMonitorKey, monitor.Key, StringComparison.OrdinalIgnoreCase)
                && string.Equals(_previewLayoutName, layout.Name, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _previewWindow ??= new HighlightOverlayWindow(_theme);
            if (_previewMonitorKey is not null
                && !string.Equals(_previewMonitorKey, monitor.Key, StringComparison.OrdinalIgnoreCase))
            {
                _previewWindow.HideOverlay(animate: false);
            }

            _previewMonitorKey = monitor.Key;
            _previewLayoutName = layout.Name;

            _previewWindow.ShowLayout(
                monitor.Key,
                monitor.WorkArea,
                layout,
                $"Preview: {layout.Name ?? "Layout"}",
                duration: null,
                highlightedZoneIndex: -1,
                gapPx: _config.General.ZoneGapPx,
                animate: AreAnimationsEnabled,
                mode: OverlayVisualMode.Preview);
        });
    }

    public void ClearPresetPreview(bool? animate = null)
    {
        PostOverlayAction(() => ClearPresetPreviewCore(animate));
    }

    public void WarmPrimaryDragHover()
    {
        PostOverlayAction(() =>
        {
            var allMonitors = _monitors.GetMonitors();
            var primary = allMonitors.FirstOrDefault(m => m.IsPrimary) ?? allMonitors.FirstOrDefault();
            if (primary is null)
            {
                return;
            }

            var layout = _layouts.GetActive(primary.Key, primary.WorkArea);
            PrepareDragHoverCore(primary, layout);
        }, DispatcherPriority.Background);
    }

    public void PrepareDragHover(MonitorInfoDto monitor, RegionLayout layout)
    {
        PostOverlayAction(() => PrepareDragHoverCore(monitor, layout), DispatcherPriority.Normal);
    }

    public void ShowDragHover(
        MonitorInfoDto monitor,
        RegionLayout layout,
        IReadOnlyList<int> hoveredZoneIndices,
        RegionRect? placementPreviewPhysical = null)
    {
        PostOverlayAction(() => ShowDragHoverCore(monitor, layout, hoveredZoneIndices, placementPreviewPhysical));
    }

    public void CompleteDragSnap(int landedZoneIndex)
    {
        _ = landedZoneIndex;
        StopDragTracking(hideOverlay: true);
    }

    public void HideDragHover()
    {
        PostOverlayAction(HideDragHoverCore);
    }

    /// <summary>
    /// Hides every overlay so a later flash cannot reuse stale monitor bounds after hot-plug or DPI change.
    /// </summary>
    public void DismissAllOverlays()
    {
        PostOverlayAction(() =>
        {
            UnhookDragLocationCore();
            HideDragHoverCore();
            ClearPresetPreviewCore(animate: false);
            foreach (var window in _windows)
            {
                window.HideOverlay(animate: false);
            }
        }, DispatcherPriority.Send);
    }

    private void OnDragLocationWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (idObject != NativeMethods.OBJID_WINDOW || idChild != NativeMethods.CHILDID_SELF)
        {
            return;
        }

        RunDragSample();
    }

    private void RunDragSample()
    {
        if (_dragSampleCallback is null)
        {
            return;
        }

        if (_dragSampleRunning)
        {
            _dragSampleAgain = true;
            return;
        }

        _dragSampleRunning = true;
        try
        {
            do
            {
                _dragSampleAgain = false;
                _dragSampleCallback?.Invoke();
            }
            while (_dragSampleAgain && _dragSampleCallback is not null);
        }
        finally
        {
            _dragSampleRunning = false;
        }
    }

    private void UnhookDragLocationCore()
    {
        _stationaryShiftTimer?.Stop();
        _dragSampleCallback = null;
        _dragSampleRunning = false;
        _dragSampleAgain = false;
        if (_dragLocationHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_dragLocationHook);
            _dragLocationHook = IntPtr.Zero;
        }
    }

    private void ClearPresetPreviewCore(bool? animate)
    {
        _previewMonitorKey = null;
        _previewLayoutName = null;
        _previewWindow?.HideOverlay(animate: animate ?? AreAnimationsEnabled);
    }

    private void PrepareDragHoverCore(MonitorInfoDto monitor, RegionLayout layout)
    {
        _hoverWindow ??= new HighlightOverlayWindow(_theme);
        _hoverWindow.PrepareScene(
            monitor.Key,
            monitor.WorkArea,
            layout,
            $"{DragHoverCaption(layout)}",
            _config.General.ZoneGapPx,
            OverlayVisualMode.DragHover);
    }

    private void ShowDragHoverCore(
        MonitorInfoDto monitor,
        RegionLayout layout,
        IReadOnlyList<int> hoveredZoneIndices,
        RegionRect? placementPreviewPhysical = null)
    {
        if (_previewMonitorKey is not null)
        {
            ClearPresetPreviewCore(animate: false);
        }

        var spanKey = hoveredZoneIndices.Count switch
        {
            0 => string.Empty,
            1 => hoveredZoneIndices[0].ToString(),
            _ => string.Join(",", hoveredZoneIndices),
        };
        var placementKey = placementPreviewPhysical is { } p
            ? $"{p.X:0},{p.Y:0},{p.Width:0},{p.Height:0}"
            : string.Empty;
        if (_hoverWindow is { IsInteractivelyVisible: true }
            && _lastHoverKey == monitor.Key
            && _lastHoverSpanKey == spanKey
            && _lastHoverPlacementKey == placementKey)
        {
            return;
        }

        _hoverWindow ??= new HighlightOverlayWindow(_theme);
        if (_lastHoverKey is not null && _lastHoverKey != monitor.Key)
        {
            _hoverWindow.HideOverlay(animate: false);
        }

        _lastHoverKey = monitor.Key;
        _lastHoverSpanKey = spanKey;
        _lastHoverPlacementKey = placementKey;
        var primary = hoveredZoneIndices.Count > 0 ? hoveredZoneIndices[0] : -1;
        _hoverWindow.ShowLayout(
            monitor.Key,
            monitor.WorkArea,
            layout,
            DragHoverCaption(layout),
            duration: null,
            highlightedZoneIndex: primary,
            highlightedZoneIndices: hoveredZoneIndices,
            gapPx: _config.General.ZoneGapPx,
            animate: false,
            mode: OverlayVisualMode.DragHover,
            placementPreviewPhysical: placementPreviewPhysical);
    }

    private string DragHoverCaption(RegionLayout layout)
    {
        var binding = new Latch.Core.Config.DragSnapBinding(
            _config.General.DragSnapEnabled,
            _config.General.DragSnapModifiers);
        var prefix = Latch.Core.Config.DragSnapModes.OverlayPrefix(binding);
        return $"{prefix} · {layout.Name ?? "Layout"}";
    }

    private void HideDragHoverCore()
    {
        _lastHoverKey = null;
        _lastHoverSpanKey = string.Empty;
        _lastHoverPlacementKey = string.Empty;
        _hoverWindow?.HideOverlay(animate: false);
    }

    private HighlightOverlayWindow AcquireWindowCore(string monitorKey)
    {
        var sameMonitor = _windows.FirstOrDefault(w => w.ActiveMonitorKey == monitorKey);
        if (sameMonitor is not null)
        {
            return sameMonitor;
        }

        var idle = _windows.FirstOrDefault(w => !w.IsVisible);
        if (idle is not null)
        {
            return idle;
        }

        var created = new HighlightOverlayWindow(_theme);
        _windows.Add(created);
        return created;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (!_overlayDispatcher.HasShutdownStarted && !_overlayDispatcher.HasShutdownFinished)
        {
            try
            {
                _overlayDispatcher.Invoke(
                    () =>
                    {
                        UnhookDragLocationCore();
                        _previewWindow?.Close();
                        _previewWindow = null;
                        _hoverWindow?.Close();
                        _hoverWindow = null;
                        foreach (var window in _windows)
                        {
                            window.Close();
                        }

                        _windows.Clear();
                        _overlayDispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
                    },
                    DispatcherPriority.Send,
                    CancellationToken.None,
                    TimeSpan.FromSeconds(2));
            }
            catch
            {
                _overlayDispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
            }
        }
    }
}
