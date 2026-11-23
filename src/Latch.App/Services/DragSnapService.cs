using Latch.App.Native;
using Latch.Core.Layout;
using Latch.Core.Regions;

namespace Latch.App.Services;

/// <summary>
/// Out-of-process Shift+Drag window snapping driven by real-time <c>EVENT_OBJECT_LOCATIONCHANGE</c>
/// notifications on <c>Latch.OverlayThread</c>. Zero DLL injection, zero global mouse hooks.
/// </summary>
public sealed class DragSnapService : IDisposable
{
    private const double SeamEnterDip = 16.0;
    private const double SeamExitHysteresisDip = 6.0;

    private readonly LayoutSession _layouts;
    private readonly MonitorService _monitors;
    private readonly HighlightService _highlight;
    private readonly WindowSnapper _snapper;
    private readonly BorderlessForceService _borderless;
    private readonly ConfigService _config;
    private readonly object _dragGate = new();

    private IntPtr _draggingHwnd;
    private bool _dragIsSoftResistant;
    private RegionRect? _dragStartBounds;
    private uint _dragStartDpi;
    private MonitorInfoDto? _activeMonitor;
    private int _hoveredZone = -1;
    private IReadOnlyList<int> _hoveredZoneIndices = Array.Empty<int>();
    private RegionRect? _hoveredSpanBounds;
    private bool _shiftEngaged;

    // Cached leaf flatten result inside the active drag session (accessed on Latch.OverlayThread).
    private string? _cachedLeavesMonitorKey;
    private RegionLayout? _cachedLeavesLayout;
    private RegionRect _cachedLeavesArea;
    private IReadOnlyList<RegionRect>? _cachedLeaves;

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

        var shiftDragEnabled = _config.General.ShiftDragSnap;
        var isSelfDrag = WindowSnapper.IsLatchMainWindow(root);
        var isSoftResistant = !isSelfDrag && BorderlessForceService.LooksSoftResistant(root);

        MonitorInfoDto? startMonitor = null;
        RegionLayout? startLayout = null;
        if (shiftDragEnabled)
        {
            startMonitor = _monitors.FromCursor() ?? _monitors.FromWindow(root);
            if (startMonitor is not null)
            {
                startLayout = _layouts.GetActive(startMonitor.Key, startMonitor.WorkArea);
            }
        }

        lock (_dragGate)
        {
            _draggingHwnd = root;
            _dragIsSoftResistant = isSoftResistant;
            _dragStartBounds = startVisible;
            _dragStartDpi = startDpi;
            _hoveredZone = -1;
            _hoveredZoneIndices = Array.Empty<int>();
            _hoveredSpanBounds = null;
            _activeMonitor = null;
            _shiftEngaged = false;
            _cachedLeavesMonitorKey = null;
            _cachedLeavesLayout = null;
            _cachedLeaves = null;
        }

        if (shiftDragEnabled)
        {
            _highlight.StartDragTracking(root, startMonitor, startLayout, SampleDragOnOverlayThread);
        }
        else
        {
            _highlight.StopDragTracking(hideOverlay: true);
        }
    }

    private void SampleDragOnOverlayThread()
    {
        IntPtr hwnd;
        bool isSoftResistant;
        uint dragDpi;
        bool wasSpanning;
        bool wasEngaged;
        lock (_dragGate)
        {
            hwnd = _draggingHwnd;
            isSoftResistant = _dragIsSoftResistant;
            dragDpi = _dragStartDpi;
            wasEngaged = _shiftEngaged;
            wasSpanning = _shiftEngaged && _hoveredZoneIndices.Count > 1;
        }

        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        if (!NativeMethods.IsWindow(hwnd))
        {
            CancelDrag();
            return;
        }

        var shiftDown = _config.General.ShiftDragSnap && NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
        if (!shiftDown)
        {
            if (wasEngaged)
            {
                lock (_dragGate)
                {
                    if (_draggingHwnd == hwnd)
                    {
                        _shiftEngaged = false;
                        _activeMonitor = null;
                        _hoveredZone = -1;
                        _hoveredZoneIndices = Array.Empty<int>();
                        _hoveredSpanBounds = null;
                    }
                }

                _highlight.HideDragHover();
            }

            return;
        }

        if (!NativeMethods.GetCursorPos(out var pt))
        {
            return;
        }

        var monitor = _monitors.FromPoint(pt.X, pt.Y);
        if (monitor is null)
        {
            return;
        }

        var area = isSoftResistant ? monitor.Bounds : monitor.WorkArea;
        var layout = _layouts.GetActive(monitor.Key, area);
        var leaves = GetOrFlattenLeaves(monitor.Key, layout, area);
        var seamTolerancePx = ComputeSeamTolerancePx(dragDpi, wasSpanning);
        var pick = ZoneSeamSpan.ResolveAtPoint(leaves, pt.X, pt.Y, seamTolerancePx);
        var zoneIndices = pick.ZoneIndices;
        var zone = zoneIndices.Count > 0 ? zoneIndices[0] : -1;

        lock (_dragGate)
        {
            if (_draggingHwnd != hwnd)
            {
                return;
            }

            _shiftEngaged = zone >= 0;
            _activeMonitor = zone >= 0 ? monitor : null;
            _hoveredZone = zone;
            _hoveredZoneIndices = zoneIndices;
            _hoveredSpanBounds = zone >= 0 ? pick.CombinedBounds : null;
        }

        if (zone >= 0)
        {
            _highlight.ShowDragHover(monitor, layout, zoneIndices);
        }
        else if (wasEngaged)
        {
            _highlight.HideDragHover();
        }
    }

    private static double ComputeSeamTolerancePx(uint dpi, bool currentlySpanning)
    {
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var dip = currentlySpanning ? SeamEnterDip + SeamExitHysteresisDip : SeamEnterDip;
        return Math.Max(ZoneSeamSpan.DefaultTolerancePx, Math.Round(dip * scale));
    }

    private IReadOnlyList<RegionRect> GetOrFlattenLeaves(
        string monitorKey,
        RegionLayout layout,
        RegionRect area)
    {
        if (_cachedLeaves is not null
            && ReferenceEquals(_cachedLeavesLayout, layout)
            && _cachedLeavesMonitorKey == monitorKey
            && _cachedLeavesArea == area)
        {
            return _cachedLeaves;
        }

        var flattened = RegionGeometry.Flatten(layout, area);
        _cachedLeavesMonitorKey = monitorKey;
        _cachedLeavesLayout = layout;
        _cachedLeavesArea = area;
        _cachedLeaves = flattened;
        return flattened;
    }

    private void EndDrag(IntPtr hwnd)
    {
        IntPtr targetHwnd;
        bool isSoftResistant;
        RegionRect? dragStartBounds;
        uint dragStartDpi;
        bool shiftHeldAtRelease;
        MonitorInfoDto? monitor;
        int zone;
        IReadOnlyList<int> zoneIndices;
        RegionRect? spanBounds;
        bool wasSpanning;
        lock (_dragGate)
        {
            if (_draggingHwnd == IntPtr.Zero
                || (hwnd != IntPtr.Zero && WindowPlacement.GetRoot(hwnd) != _draggingHwnd))
            {
                return;
            }

            targetHwnd = _draggingHwnd;
            isSoftResistant = _dragIsSoftResistant;
            dragStartBounds = _dragStartBounds;
            dragStartDpi = _dragStartDpi;
            shiftHeldAtRelease = _config.General.ShiftDragSnap && NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
            monitor = _activeMonitor;
            zone = _hoveredZone;
            zoneIndices = _hoveredZoneIndices;
            spanBounds = _hoveredSpanBounds;
            wasSpanning = _shiftEngaged && _hoveredZoneIndices.Count > 1;
        }

        // Refresh cursor hit-test on release so quick Shift+Drops resolve accurately.
        if (shiftHeldAtRelease && NativeMethods.GetCursorPos(out var releasePt))
        {
            var releaseMonitor = _monitors.FromPoint(releasePt.X, releasePt.Y);
            if (releaseMonitor is not null)
            {
                var area = isSoftResistant
                    ? releaseMonitor.Bounds
                    : releaseMonitor.WorkArea;
                var layout = _layouts.GetActive(releaseMonitor.Key, area);
                var leaves = RegionGeometry.Flatten(layout, area);
                var seamTolerancePx = ComputeSeamTolerancePx(dragStartDpi, wasSpanning);
                var pick = ZoneSeamSpan.ResolveAtPoint(leaves, releasePt.X, releasePt.Y, seamTolerancePx);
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
                    _highlight.StopDragTracking(hideOverlay: true);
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

    private void ResetDragState()
    {
        IntPtr previousHwnd;
        lock (_dragGate)
        {
            previousHwnd = _draggingHwnd;
            _draggingHwnd = IntPtr.Zero;
            _dragIsSoftResistant = false;
            _dragStartBounds = null;
            _dragStartDpi = 0;
            _activeMonitor = null;
            _hoveredZone = -1;
            _hoveredZoneIndices = Array.Empty<int>();
            _hoveredSpanBounds = null;
            _shiftEngaged = false;
            _cachedLeavesMonitorKey = null;
            _cachedLeavesLayout = null;
            _cachedLeaves = null;
        }

        if (previousHwnd != IntPtr.Zero)
        {
            _snapper.ClearPendingPreDragBounds(previousHwnd);
        }
    }

    private void CancelDrag()
    {
        ResetDragState();
        _highlight.StopDragTracking(hideOverlay: true);
    }

    public void Dispose() => CancelDrag();
}
