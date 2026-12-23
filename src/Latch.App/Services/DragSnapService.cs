using System.Runtime.InteropServices;
using Latch.App.Native;
using Latch.Core.Config;
using Latch.Core.Layout;
using Latch.Core.Regions;

namespace Latch.App.Services;

/// <summary>
/// Out-of-process Shift+Drag window snapping driven by real-time <c>EVENT_OBJECT_LOCATIONCHANGE</c>
/// notifications on <c>Latch.OverlayThread</c>. Zero DLL injection. A temporary WH_MOUSE_LL
/// hook is installed only while a drag is active so mouse-wheel can switch presets.
/// </summary>
public sealed class DragSnapService : IDisposable
{
    private const double SeamEnterDip = 16.0;
    private const double SeamExitHysteresisDip = 6.0;
    private const double DistanceSnapPx = 12.0;

    private readonly LayoutSession _layouts;
    private readonly MonitorService _monitors;
    private readonly HighlightService _highlight;
    private readonly WindowSnapper _snapper;
    private readonly BorderlessForceService _borderless;
    private readonly ConfigService _config;
    private readonly SpatialMemoryService? _spatialMemory;
    private readonly object _dragGate = new();
    private readonly NativeMethods.LowLevelMouseProc _mouseProc;
    private readonly HashSet<int> _heldDigitKeys = [];

    private static readonly TimeSpan MaximizeSnapSuppressAfterDrag = TimeSpan.FromMilliseconds(450);

    private IntPtr _draggingHwnd;
    private IntPtr _recentDragEndHwnd;
    private DateTime _recentDragEndUtc;
    private bool _dragIsSoftResistant;
    private RegionRect? _dragStartBounds;
    private uint _dragStartDpi;
    private MonitorInfoDto? _activeMonitor;
    private int _hoveredZone = -1;
    private IReadOnlyList<int> _hoveredZoneIndices = Array.Empty<int>();
    private RegionRect? _hoveredSpanBounds;
    private bool _shiftEngaged;
    private IntPtr _mouseHook;
    private RegionRect? _distanceSnapTarget;

    // Cached leaf flatten result inside the active drag session (accessed on Latch.OverlayThread).
    private string? _cachedLeavesMonitorKey;
    private RegionLayout? _cachedLeavesLayout;
    private RegionRect _cachedLeavesArea;
    private IReadOnlyList<RegionRect>? _cachedLeaves;
    private HashSet<int>? _cachedOccupiedZones;
    private string? _cachedOccupiedMonitorKey;
    private RegionLayout? _cachedOccupiedLayout;
    private RegionRect _cachedOccupiedArea;
    private int? _cachedPreferredZone;
    private string? _cachedPreferredMonitorKey;
    private string? _cachedPreferredLayoutName;
    private bool _preferredZoneResolved;

    public DragSnapService(
        LayoutSession layouts,
        MonitorService monitors,
        HighlightService highlight,
        WindowSnapper snapper,
        BorderlessForceService borderless,
        ConfigService config,
        SpatialMemoryService? spatialMemory = null)
    {
        _layouts = layouts;
        _monitors = monitors;
        _highlight = highlight;
        _snapper = snapper;
        _borderless = borderless;
        _config = config;
        _spatialMemory = spatialMemory;
        _mouseProc = OnMouseHook;
    }

    public event Action<string>? StatusChanged;
    public event Action<bool>? DragActiveChanged;
    private List<(IntPtr Hwnd, RegionRect Bounds)>? _distanceSnapWindows;

    /// <summary>
    /// When drag-to-snap is enabled, skip maximize-into-zone for windows that are mid-drag
    /// or just finished a drag (Aero snap-to-top maximize must not also zone-snap).
    /// </summary>
    public bool ShouldSuppressMaximizeZoneSnap(IntPtr hwnd)
    {
        if (!_config.General.DragSnapEnabled || hwnd == IntPtr.Zero)
        {
            return false;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        lock (_dragGate)
        {
            if (_draggingHwnd != IntPtr.Zero && _draggingHwnd == root)
            {
                return true;
            }

            return _recentDragEndHwnd == root
                   && DateTime.UtcNow - _recentDragEndUtc < MaximizeSnapSuppressAfterDrag;
        }
    }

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
                if (_config.General.PackOnVacate)
                {
                    _snapper.TryPackTowardVacatedWindow(evt.Hwnd, _borderless);
                }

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

        var zoneSnapEnabled = _config.General.DragSnapEnabled;
        var isSelfDrag = WindowSnapper.IsLatchMainWindow(root);
        var isSoftResistant = !isSelfDrag && BorderlessForceService.LooksSoftResistant(root);

        MonitorInfoDto? startMonitor = null;
        RegionLayout? startLayout = null;
        if (zoneSnapEnabled)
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
            _distanceSnapTarget = null;
            _cachedLeavesMonitorKey = null;
            _cachedLeavesLayout = null;
            _cachedLeaves = null;
            ClearDragPickCaches();
            _heldDigitKeys.Clear();
        }

        InstallMouseHook();
        _highlight.StartDragTracking(root, startMonitor, startLayout, SampleDragOnOverlayThread);
        DragActiveChanged?.Invoke(true);
    }

    private bool IsZoneSnapModifierActive()
    {
        if (!_config.General.DragSnapEnabled)
        {
            return false;
        }

        return DragSnapModes.IsModifierChordDown(
            _config.General.DragSnapModifiers,
            NativeMethods.IsKeyDown);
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

        if (!NativeMethods.GetCursorPos(out var pt))
        {
            return;
        }

        var monitor = _monitors.FromPoint(pt.X, pt.Y);
        if (monitor is null)
        {
            return;
        }

        if (IsZoneSnapModifierActive())
        {
            TryConsumeDigitPresetSwitch(monitor);
            var area = isSoftResistant ? monitor.Bounds : monitor.WorkArea;
            var layout = _layouts.GetActive(monitor.Key, area);
            var leaves = GetOrFlattenLeaves(monitor.Key, layout, area);
            var seamTolerancePx = ComputeSeamTolerancePx(dragDpi, wasSpanning);
            var pick = ZoneSeamSpan.ResolveAtPoint(leaves, pt.X, pt.Y, seamTolerancePx);
            var zoneIndices = pick.ZoneIndices;
            var zone = zoneIndices.Count > 0 ? zoneIndices[0] : -1;
            RegionRect? spanBounds = pick.CombinedBounds;

            // Single-zone picks: empty-zone gravity + soft spatial memory magnets.
            if (zone >= 0 && zoneIndices.Count == 1)
            {
                if (_config.General.PreferEmptyZones)
                {
                    var occupied = GetOrCollectOccupiedZones(leaves, hwnd, monitor.Key, layout, area);
                    zone = ZoneOccupancy.BiasDragPickTowardEmpty(leaves, zone, pt.X, pt.Y, occupied);
                }

                if (_spatialMemory is not null)
                {
                    var preferred = GetOrResolvePreferredZone(hwnd, monitor.Key, layout.Name);
                    if (preferred is int pref)
                    {
                        zone = ZoneOccupancy.BiasDragPickTowardPreferred(leaves, zone, pref, pt.X, pt.Y);
                    }
                }

                zoneIndices = [zone];
                spanBounds = leaves[zone];
            }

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
                _hoveredSpanBounds = zone >= 0 ? spanBounds : null;
                _distanceSnapTarget = null;
            }

            if (zone >= 0)
            {
                var gap = isSoftResistant ? 0 : _config.General.ZoneGapPx;
                var rawTarget = spanBounds ?? leaves[zone];
                var zoneTarget = RegionGeometry.ApplyGap(rawTarget, gap);
                var placement = _snapper.PredictSoftPlacementRect(hwnd, zoneTarget);
                _highlight.ShowDragHover(monitor, layout, zoneIndices, placement);
            }
            else if (wasEngaged)
            {
                _highlight.HideDragHover();
            }

            return;
        }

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

        // Distance snap as an assist when a modifier chord is required but not held.
        if (_config.General.DragSnapEnabled && _config.General.DragSnapModifiers != 0)
        {
            TryUpdateDistanceSnap(hwnd, pt.X, pt.Y);
        }
        else
        {
            lock (_dragGate)
            {
                _distanceSnapTarget = null;
            }
        }
    }

    private void TryConsumeDigitPresetSwitch(MonitorInfoDto monitor)
    {
        for (var digit = 1; digit <= 9; digit++)
        {
            var vk = 0x30 + digit; // '1'..'9'
            var down = NativeMethods.IsKeyDown(vk);
            if (down)
            {
                if (_heldDigitKeys.Add(vk))
                {
                    var layout = _layouts.ApplyPresetByIndex(monitor.Key, digit - 1);
                    if (layout is not null)
                    {
                        _cachedLeaves = null;
                        ClearDragPickCaches();
                        _highlight.FlashLayout(monitor, layout, TimeSpan.FromMilliseconds(700));
                        StatusChanged?.Invoke($"Layout: {layout.Name}");
                    }
                }
            }
            else
            {
                _heldDigitKeys.Remove(vk);
            }
        }
    }

    private void CyclePresetWhileDragging(int direction)
    {
        MonitorInfoDto? monitor;
        lock (_dragGate)
        {
            if (_draggingHwnd == IntPtr.Zero || !_shiftEngaged)
            {
                monitor = _monitors.FromCursor();
            }
            else
            {
                monitor = _activeMonitor ?? _monitors.FromCursor();
            }
        }

        if (monitor is null)
        {
            return;
        }

        var layout = _layouts.CyclePresets(monitor.Key, names: null, direction);
        _cachedLeaves = null;
        ClearDragPickCaches();
        _highlight.FlashLayout(monitor, layout, TimeSpan.FromMilliseconds(700));
        StatusChanged?.Invoke($"Layout: {layout.Name}");
    }

    private void TryUpdateDistanceSnap(IntPtr draggingHwnd, int cursorX, int cursorY)
    {
        if (!WindowPlacement.TryGetVisibleBounds(draggingHwnd, out var self))
        {
            lock (_dragGate)
            {
                _distanceSnapTarget = null;
            }

            return;
        }

        RegionRect? best = null;
        var bestDist = DistanceSnapPx + 1;
        foreach (var other in GetOrCacheDistanceSnapWindows(draggingHwnd))
        {
            if (other.Hwnd == draggingHwnd)
            {
                continue;
            }

            var otherBounds = other.Bounds;

            // Snap left edge to other's right, etc.
            TryEdge(self.X, otherBounds.Right, self.Y, self.Bottom, otherBounds.Y, otherBounds.Bottom, horizontal: true, out var d1, out var x1);
            TryEdge(self.Right, otherBounds.X, self.Y, self.Bottom, otherBounds.Y, otherBounds.Bottom, horizontal: true, out var d2, out var x2);
            TryEdge(self.Y, otherBounds.Bottom, self.X, self.Right, otherBounds.X, otherBounds.Right, horizontal: false, out var d3, out var y1);
            TryEdge(self.Bottom, otherBounds.Y, self.X, self.Right, otherBounds.X, otherBounds.Right, horizontal: false, out var d4, out var y2);

            void Consider(double dist, RegionRect candidate)
            {
                if (dist <= DistanceSnapPx && dist < bestDist)
                {
                    bestDist = dist;
                    best = candidate;
                }
            }

            if (d1 <= DistanceSnapPx)
            {
                Consider(d1, new RegionRect(x1, self.Y, self.Width, self.Height));
            }

            if (d2 <= DistanceSnapPx)
            {
                Consider(d2, new RegionRect(x2 - self.Width, self.Y, self.Width, self.Height));
            }

            if (d3 <= DistanceSnapPx)
            {
                Consider(d3, new RegionRect(self.X, y1, self.Width, self.Height));
            }

            if (d4 <= DistanceSnapPx)
            {
                Consider(d4, new RegionRect(self.X, y2 - self.Height, self.Width, self.Height));
            }
        }

        lock (_dragGate)
        {
            _distanceSnapTarget = best;
        }

        static void TryEdge(
            double movingEdge,
            double anchorEdge,
            double a0,
            double a1,
            double b0,
            double b1,
            bool horizontal,
            out double dist,
            out double snapped)
        {
            dist = Math.Abs(movingEdge - anchorEdge);
            snapped = anchorEdge;
            if (a1 < b0 - 0.5 || b1 < a0 - 0.5)
            {
                dist = double.MaxValue;
            }

            _ = horizontal;
        }
    }

    private IReadOnlyList<(IntPtr Hwnd, RegionRect Bounds)> GetOrCacheDistanceSnapWindows(IntPtr draggingHwnd)
    {
        if (_distanceSnapWindows is not null)
        {
            return _distanceSnapWindows;
        }

        var windows = new List<(IntPtr Hwnd, RegionRect Bounds)>();
        foreach (var info in _snapper.GetOpenSnappableWindows())
        {
            if (info.Hwnd == draggingHwnd || !WindowPlacement.TryGetVisibleBounds(info.Hwnd, out var bounds))
            {
                continue;
            }

            windows.Add((info.Hwnd, bounds));
        }

        _distanceSnapWindows = windows;
        return windows;
    }

    private IntPtr OnMouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam.ToInt32() == NativeMethods.WM_MOUSEWHEEL)
        {
            bool allowWheel;
            lock (_dragGate)
            {
                allowWheel = _draggingHwnd != IntPtr.Zero
                             && _shiftEngaged
                             && IsZoneSnapModifierActive();
            }

            if (allowWheel)
            {
                var info = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                var delta = (short)((info.mouseData >> 16) & 0xffff);
                CyclePresetWhileDragging(delta > 0 ? -1 : 1);
            }
        }

        return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private void InstallMouseHook()
    {
        if (_mouseHook != IntPtr.Zero)
        {
            return;
        }

        _mouseHook = NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_MOUSE_LL,
            _mouseProc,
            NativeMethods.GetModuleHandle(null),
            0);
    }

    private void UninstallMouseHook()
    {
        if (_mouseHook == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.UnhookWindowsHookEx(_mouseHook);
        _mouseHook = IntPtr.Zero;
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

    private HashSet<int> GetOrCollectOccupiedZones(
        IReadOnlyList<RegionRect> leaves,
        IntPtr hwnd,
        string monitorKey,
        RegionLayout layout,
        RegionRect area)
    {
        if (_cachedOccupiedZones is not null
            && ReferenceEquals(_cachedOccupiedLayout, layout)
            && _cachedOccupiedMonitorKey == monitorKey
            && _cachedOccupiedArea == area)
        {
            return _cachedOccupiedZones;
        }

        var occupied = _snapper.CollectOccupiedZoneIndices(leaves, hwnd);
        _cachedOccupiedZones = occupied;
        _cachedOccupiedMonitorKey = monitorKey;
        _cachedOccupiedLayout = layout;
        _cachedOccupiedArea = area;
        return occupied;
    }

    private int? GetOrResolvePreferredZone(IntPtr hwnd, string monitorKey, string? layoutName)
    {
        if (_preferredZoneResolved
            && _cachedPreferredMonitorKey == monitorKey
            && string.Equals(_cachedPreferredLayoutName, layoutName, StringComparison.OrdinalIgnoreCase))
        {
            return _cachedPreferredZone;
        }

        _cachedPreferredZone = _spatialMemory?.TryGetPreferredZone(hwnd, monitorKey, layoutName);
        _cachedPreferredMonitorKey = monitorKey;
        _cachedPreferredLayoutName = layoutName;
        _preferredZoneResolved = true;
        return _cachedPreferredZone;
    }

    private void ClearDragPickCaches()
    {
        _cachedOccupiedZones = null;
        _cachedOccupiedMonitorKey = null;
        _cachedOccupiedLayout = null;
        _cachedOccupiedArea = default;
        _cachedPreferredZone = null;
        _cachedPreferredMonitorKey = null;
        _cachedPreferredLayoutName = null;
        _preferredZoneResolved = false;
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
            shiftHeldAtRelease = IsZoneSnapModifierActive();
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
                    if (zoneIndices.Count == 1)
                    {
                        if (_config.General.PreferEmptyZones)
                        {
                            var occupied = GetOrCollectOccupiedZones(
                                leaves, targetHwnd, releaseMonitor.Key, layout, area);
                            zone = ZoneOccupancy.BiasDragPickTowardEmpty(
                                leaves, zone, releasePt.X, releasePt.Y, occupied);
                        }

                        if (_spatialMemory is not null)
                        {
                            var preferred = GetOrResolvePreferredZone(
                                targetHwnd, releaseMonitor.Key, layout.Name);
                            if (preferred is int pref)
                            {
                                zone = ZoneOccupancy.BiasDragPickTowardPreferred(
                                    leaves, zone, pref, releasePt.X, releasePt.Y);
                            }
                        }

                        zoneIndices = [zone];
                        spanBounds = leaves[zone];
                    }
                }
            }
        }

        RegionRect? distanceTarget;
        lock (_dragGate)
        {
            distanceTarget = _distanceSnapTarget;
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
                    if (zoneIndices.Count == 1)
                    {
                        var area = isSoftResistant ? monitor.Bounds : monitor.WorkArea;
                        var layoutName = _layouts.GetActive(monitor.Key, area).Name;
                        _spatialMemory?.Remember(targetHwnd, monitor.Key, zone, layoutName);
                    }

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

        if (!shiftHeldAtRelease && distanceTarget is { } distRect)
        {
            try
            {
                if (_snapper.Place(
                        targetHwnd,
                        distRect,
                        cornerStyle: WindowSnapper.LatchedCornerStyle.Preserve))
                {
                    StatusChanged?.Invoke("Snapped to nearby window.");
                }
            }
            finally
            {
                CancelDrag();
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
            if (previousHwnd != IntPtr.Zero)
            {
                _recentDragEndHwnd = previousHwnd;
                _recentDragEndUtc = DateTime.UtcNow;
            }

            _draggingHwnd = IntPtr.Zero;
            _dragIsSoftResistant = false;
            _dragStartBounds = null;
            _dragStartDpi = 0;
            _activeMonitor = null;
            _hoveredZone = -1;
            _hoveredZoneIndices = Array.Empty<int>();
            _hoveredSpanBounds = null;
            _shiftEngaged = false;
            _distanceSnapTarget = null;
            _distanceSnapWindows = null;
            _cachedLeavesMonitorKey = null;
            _cachedLeavesLayout = null;
            _cachedLeaves = null;
            ClearDragPickCaches();
            _heldDigitKeys.Clear();
        }

        UninstallMouseHook();
        if (previousHwnd != IntPtr.Zero)
        {
            DragActiveChanged?.Invoke(false);
        }

        if (previousHwnd != IntPtr.Zero)
        {
            _snapper.ClearPendingPreDragBounds(previousHwnd);
        }
    }

    public void CancelActiveDrag() => CancelDrag();

    private void CancelDrag()
    {
        ResetDragState();
        _highlight.StopDragTracking(hideOverlay: true);
    }

    public void Dispose() => CancelDrag();
}
