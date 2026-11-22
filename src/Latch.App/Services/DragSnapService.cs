using System.Threading;
using System.Windows.Threading;
using Latch.App.Native;
using Latch.Core.Layout;
using Latch.Core.Regions;
using BackgroundTimer = System.Threading.Timer;
using WpfApplication = System.Windows.Application;

namespace Latch.App.Services;

/// <summary>
/// Out-of-process Shift+Drag window snapping using WinEvent MOVESIZESTART/END + cursor polling.
/// Zero DLL injection, zero mouse hooks.
/// </summary>
public sealed class DragSnapService : IDisposable
{
    private readonly LayoutSession _layouts;
    private readonly MonitorService _monitors;
    private readonly HighlightService _highlight;
    private readonly WindowSnapper _snapper;
    private readonly BorderlessForceService _borderless;
    private readonly ConfigService _config;
    private readonly DispatcherTimer _pollTimer;
    private readonly object _dragGate = new();

    private BackgroundTimer? _selfPoll;
    private int _selfPollBusy;
    private int _selfHighlightPending;
    private IntPtr _draggingHwnd;
    private RegionRect? _dragStartBounds;
    private uint _dragStartDpi;
    private MonitorInfoDto? _activeMonitor;
    private int _hoveredZone = -1;
    private IReadOnlyList<int> _hoveredZoneIndices = Array.Empty<int>();
    private RegionRect? _hoveredSpanBounds;
    private bool _shiftEngaged;

    public DragSnapService(
        LayoutSession layouts,
        MonitorService monitors,
        HighlightService highlight,
        WindowSnapper snapper,
        BorderlessForceService borderless,
        ConfigService config)
    {
        _layouts = layouts;
        _monitors = monitors;
        _highlight = highlight;
        _snapper = snapper;
        _borderless = borderless;
        _config = config;

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _pollTimer.Tick += OnPollTick;
    }

    public event Action<string>? StatusChanged;

    public void Handle(WindowLifecycleEvent evt)
    {
        switch (evt.Kind)
        {
            case WindowLifecycleKind.MoveSizeStart:
                BeginDrag(evt.Hwnd);
                break;
            case WindowLifecycleKind.MoveSizeEnd:
                EndDrag(evt.Hwnd);
                break;
            case WindowLifecycleKind.Destroyed:
                _snapper.NotifyWindowDestroyed(evt.Hwnd);
                if (_draggingHwnd != IntPtr.Zero && _draggingHwnd == WindowPlacement.GetRoot(evt.Hwnd))
                {
                    CancelDrag();
                }

                break;
            case WindowLifecycleKind.Hidden:
                if (_draggingHwnd != IntPtr.Zero && _draggingHwnd == WindowPlacement.GetRoot(evt.Hwnd))
                {
                    CancelDrag();
                }

                break;
        }
    }

    private void BeginDrag(IntPtr hwnd)
    {
        if (!WindowSnapper.IsSnappable(hwnd))
        {
            return;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        var startVisible = WindowPlacement.TryGetVisibleBounds(root, out var visBounds)
            ? visBounds
            : (RegionRect?)null;
        var startDpi = NativeMethods.GetDpiForWindow(root);

        if (WindowPlacement.TryGetPreMaximizeVisibleBounds(root, out var preDragNormal))
        {
            _snapper.SetPendingPreDragBounds(root, preDragNormal, startDpi);
        }

        // The dashboard's own move loop runs on this UI thread, so a DispatcherTimer
        // never ticks until the drag ends. Sample that drag on a thread-pool timer.
        var shiftDragEnabled = _config.General.ShiftDragSnap;
        var selfDrag = shiftDragEnabled && WindowSnapper.IsLatchMainWindow(root);
        BackgroundTimer? previousPoll;
        lock (_dragGate)
        {
            previousPoll = _selfPoll;
            _selfPoll = null;
            _draggingHwnd = root;
            _dragStartBounds = startVisible;
            _dragStartDpi = startDpi;
            _hoveredZone = -1;
            _hoveredZoneIndices = Array.Empty<int>();
            _hoveredSpanBounds = null;
            _activeMonitor = null;
            _shiftEngaged = false;
            Volatile.Write(ref _selfHighlightPending, 0);
            if (selfDrag)
            {
                _selfPoll = new BackgroundTimer(OnSelfPoll, null, 16, 16);
            }
        }

        previousPoll?.Dispose();
        if (!shiftDragEnabled || selfDrag)
        {
            _pollTimer.Stop();
        }
        else
        {
            _pollTimer.Start();
        }
    }

    private void OnSelfPoll(object? _)
    {
        if (Interlocked.Exchange(ref _selfPollBusy, 1) != 0)
        {
            return;
        }

        try
        {
            IntPtr hwnd;
            lock (_dragGate)
            {
                hwnd = _draggingHwnd;
            }

            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            var dispatcher = WpfApplication.Current?.Dispatcher;
            if (!NativeMethods.IsWindow(hwnd) || !_config.General.ShiftDragSnap)
            {
                dispatcher?.BeginInvoke(CancelDrag);
                return;
            }

            var shiftDown = NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
            MonitorInfoDto? monitor = null;
            var zone = -1;
            IReadOnlyList<int> zoneIndices = Array.Empty<int>();
            RegionRect? spanBounds = null;
            if (shiftDown && NativeMethods.GetCursorPos(out var pt))
            {
                monitor = _monitors.FromCursor();
                if (monitor is not null)
                {
                    var layout = _layouts.GetActive(monitor.Key, monitor.WorkArea);
                    var leaves = RegionGeometry.Flatten(layout, monitor.WorkArea);
                    var pick = ZoneSeamSpan.ResolveAtPoint(leaves, pt.X, pt.Y);
                    zoneIndices = pick.ZoneIndices;
                    spanBounds = pick.CombinedBounds;
                    zone = zoneIndices.Count > 0 ? zoneIndices[0] : -1;
                }
            }

            bool needsUiUpdate;
            lock (_dragGate)
            {
                if (_draggingHwnd != hwnd)
                {
                    return;
                }

                if (!shiftDown)
                {
                    needsUiUpdate = _shiftEngaged;
                    _shiftEngaged = false;
                    _hoveredZone = -1;
                    _hoveredZoneIndices = Array.Empty<int>();
                    _hoveredSpanBounds = null;
                    _activeMonitor = null;
                }
                else
                {
                    var wasEngaged = _shiftEngaged;
                    _shiftEngaged = monitor is not null && zone >= 0;
                    _activeMonitor = monitor;
                    _hoveredZone = zone;
                    _hoveredZoneIndices = zoneIndices;
                    _hoveredSpanBounds = spanBounds;
                    needsUiUpdate = _shiftEngaged || wasEngaged;
                }
            }

            if (needsUiUpdate && Interlocked.Exchange(ref _selfHighlightPending, 1) == 0)
            {
                dispatcher?.BeginInvoke(ApplySelfDragHighlight);
            }
        }
        catch
        {
            // Never let a background timer exception terminate the process.
        }
        finally
        {
            Volatile.Write(ref _selfPollBusy, 0);
        }
    }

    private void ApplySelfDragHighlight()
    {
        Volatile.Write(ref _selfHighlightPending, 0);

        bool dragging;
        bool shift;
        MonitorInfoDto? monitor;
        int zone;
        IReadOnlyList<int> zoneIndices;
        lock (_dragGate)
        {
            dragging = _draggingHwnd != IntPtr.Zero;
            shift = _shiftEngaged;
            monitor = _activeMonitor;
            zone = _hoveredZone;
            zoneIndices = _hoveredZoneIndices;
        }

        if (!dragging)
        {
            return;
        }

        if (!shift || monitor is null || zone < 0)
        {
            _highlight.HideDragHover();
            return;
        }

        var layout = _layouts.GetActive(monitor.Key, monitor.WorkArea);
        _highlight.ShowDragHover(monitor, layout, zoneIndices);
    }

    private void OnPollTick(object? sender, EventArgs e)
    {
        if (_draggingHwnd == IntPtr.Zero || !NativeMethods.IsWindow(_draggingHwnd))
        {
            CancelDrag();
            return;
        }

        if (!_config.General.ShiftDragSnap)
        {
            if (_shiftEngaged)
            {
                _shiftEngaged = false;
                _hoveredZone = -1;
                _hoveredZoneIndices = Array.Empty<int>();
                _hoveredSpanBounds = null;
                _highlight.HideDragHover();
            }

            _pollTimer.Stop();
            return;
        }

        var shiftDown = NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
        if (!shiftDown)
        {
            if (_shiftEngaged)
            {
                _shiftEngaged = false;
                _hoveredZone = -1;
                _hoveredZoneIndices = Array.Empty<int>();
                _hoveredSpanBounds = null;
                _highlight.HideDragHover();
            }

            return;
        }

        if (!NativeMethods.GetCursorPos(out var pt))
        {
            return;
        }

        var monitor = _monitors.FromCursor();
        if (monitor is null)
        {
            return;
        }

        var area = BorderlessForceService.LooksSoftResistant(_draggingHwnd)
            ? monitor.Bounds
            : monitor.WorkArea;
        var layout = _layouts.GetActive(monitor.Key, area);
        var leaves = RegionGeometry.Flatten(layout, area);
        var pick = ZoneSeamSpan.ResolveAtPoint(leaves, pt.X, pt.Y);

        _shiftEngaged = pick.ZoneIndices.Count > 0;
        _activeMonitor = monitor;
        _hoveredZoneIndices = pick.ZoneIndices;
        _hoveredSpanBounds = pick.CombinedBounds;
        _hoveredZone = _hoveredZoneIndices.Count > 0 ? _hoveredZoneIndices[0] : -1;
        if (_hoveredZone >= 0)
        {
            _highlight.ShowDragHover(monitor, layout, _hoveredZoneIndices);
        }
        else
        {
            _highlight.HideDragHover();
        }
    }

    private void EndDrag(IntPtr hwnd)
    {
        IntPtr targetHwnd;
        RegionRect? dragStartBounds;
        uint dragStartDpi;
        bool shiftHeldAtRelease;
        MonitorInfoDto? monitor;
        int zone;
        IReadOnlyList<int> zoneIndices;
        RegionRect? spanBounds;
        lock (_dragGate)
        {
            if (_draggingHwnd == IntPtr.Zero
                || (hwnd != IntPtr.Zero && WindowPlacement.GetRoot(hwnd) != _draggingHwnd))
            {
                return;
            }

            targetHwnd = _draggingHwnd;
            dragStartBounds = _dragStartBounds;
            dragStartDpi = _dragStartDpi;
            shiftHeldAtRelease = _config.General.ShiftDragSnap && NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
            monitor = _activeMonitor;
            zone = _hoveredZone;
            zoneIndices = _hoveredZoneIndices;
            spanBounds = _hoveredSpanBounds;
        }

        // Refresh cursor hit-test on release so quick Shift+Drops (<16ms poll window) resolve accurately.
        if (shiftHeldAtRelease && NativeMethods.GetCursorPos(out var releasePt))
        {
            var releaseMonitor = _monitors.FromCursor();
            if (releaseMonitor is not null)
            {
                var area = BorderlessForceService.LooksSoftResistant(targetHwnd)
                    ? releaseMonitor.Bounds
                    : releaseMonitor.WorkArea;
                var layout = _layouts.GetActive(releaseMonitor.Key, area);
                var leaves = RegionGeometry.Flatten(layout, area);
                var pick = ZoneSeamSpan.ResolveAtPoint(leaves, releasePt.X, releasePt.Y);
                if (pick.ZoneIndices.Count > 0)
                {
                    monitor = releaseMonitor;
                    zoneIndices = pick.ZoneIndices;
                    spanBounds = pick.CombinedBounds;
                    zone = pick.ZoneIndices[0];
                }
            }
        }

        var shouldSnap = shiftHeldAtRelease && monitor is not null && zone >= 0;
        if (shouldSnap && monitor is not null)
        {
            StopPollingTimers();

            try
            {
                var snapped = zoneIndices.Count > 1 && spanBounds is { } bounds
                    ? _snapper.TrySnapOrForceToRegionRect(targetHwnd, bounds, _borderless, monitor)
                    : _snapper.TrySnapOrForceToZoneIndex(targetHwnd, zone, _borderless, monitor);
                if (snapped)
                {
                    _highlight.CompleteDragSnap(zone);
                    var title = WindowSnapper.TryGetTitle(targetHwnd);
                    var zoneLabel = zoneIndices.Count > 1
                        ? $"Zones {string.Join("–", zoneIndices.Select(i => i + 1))}"
                        : $"Zone {zone + 1}";
                    StatusChanged?.Invoke(
                        string.IsNullOrWhiteSpace(title)
                            ? $"Latched window into {zoneLabel}."
                            : $"Latched “{title}” into {zoneLabel}.");
                }
                else
                {
                    _highlight.HideDragHover();
                }
            }
            finally
            {
                ResetDragState();
            }

            return;
        }

        CancelDrag();

        // Dragging a latched (and unpinned) window out of its zone without holding Shift
        // restores its pre-latch dimensions under the cursor; manual border resizing clears latched state.
        if (!_borderless.IsWindowPinned(targetHwnd)
            && _snapper.HasPreLatchState(targetHwnd)
            && dragStartBounds is { } startBounds
            && WindowPlacement.TryGetVisibleBounds(targetHwnd, out var endBounds))
        {
            var endDpi = NativeMethods.GetDpiForWindow(targetHwnd);
            var dpiScale = dragStartDpi > 0 && endDpi > 0
                ? (double)endDpi / dragStartDpi
                : 1.0;

            if (PreLatchRestoreMath.IsDragMoveWithoutResize(startBounds, endBounds, dpiScale))
            {
                if (_snapper.TryRestoreFromDrag(targetHwnd, endBounds, _borderless))
                {
                    var title = WindowSnapper.TryGetTitle(targetHwnd);
                    StatusChanged?.Invoke(
                        string.IsNullOrWhiteSpace(title)
                            ? "Unlatched window."
                            : $"Unlatched “{title}”.");
                }
            }
            else if (PreLatchRestoreMath.DidSizeChangeDuringDrag(startBounds, endBounds, dpiScale))
            {
                _snapper.ClearPreLatchState(targetHwnd);
            }
        }
    }

    private void StopPollingTimers()
    {
        BackgroundTimer? selfPoll;
        lock (_dragGate)
        {
            selfPoll = _selfPoll;
            _selfPoll = null;
            Volatile.Write(ref _selfHighlightPending, 0);
        }

        _pollTimer.Stop();
        selfPoll?.Dispose();
    }

    private void ResetDragState()
    {
        BackgroundTimer? selfPoll;
        IntPtr previousHwnd;
        lock (_dragGate)
        {
            selfPoll = _selfPoll;
            _selfPoll = null;
            previousHwnd = _draggingHwnd;
            _draggingHwnd = IntPtr.Zero;
            _dragStartBounds = null;
            _dragStartDpi = 0;
            _activeMonitor = null;
            _hoveredZone = -1;
            _hoveredZoneIndices = Array.Empty<int>();
            _hoveredSpanBounds = null;
            _shiftEngaged = false;
            Volatile.Write(ref _selfHighlightPending, 0);
        }

        _pollTimer.Stop();
        selfPoll?.Dispose();
        if (previousHwnd != IntPtr.Zero)
        {
            _snapper.ClearPendingPreDragBounds(previousHwnd);
        }
    }

    private void CancelDrag()
    {
        ResetDragState();
        _highlight.HideDragHover();
    }

    public void Dispose() => CancelDrag();
}
