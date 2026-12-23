using System.IO;
using System.Text;
using Latch.App.Native;
using Latch.Core.Layout;
using Latch.Core.Regions;

namespace Latch.App.Services;

public sealed record OpenWindowInfo(
    IntPtr Hwnd,
    string Title,
    string ExeName,
    MonitorInfoDto? Monitor,
    string? ExePath = null)
{
    public string DisplayLabel =>
        string.IsNullOrWhiteSpace(ExeName)
            ? Title
            : $"{Title}  ({ExeName})";
}

public sealed class WindowSnapper(
    LayoutSession layouts,
    MonitorService monitors,
    ConfigService config,
    WindowSnapAnimator? animator = null)
{
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW",
        "Windows.UI.Core.CoreWindow",
        "ForegroundStaging",
    };

    private const int RestoredStyleMask =
        NativeMethods.WS_POPUP
        | NativeMethods.WS_CAPTION
        | NativeMethods.WS_BORDER
        | NativeMethods.WS_DLGFRAME
        | NativeMethods.WS_SYSMENU
        | NativeMethods.WS_THICKFRAME
        | NativeMethods.WS_CLIPSIBLINGS
        | NativeMethods.WS_CLIPCHILDREN;

    private const int RestoredExStyleMask =
        NativeMethods.WS_EX_TOPMOST
        | NativeMethods.WS_EX_DLGMODALFRAME
        | NativeMethods.WS_EX_TOOLWINDOW
        | NativeMethods.WS_EX_APPWINDOW;

    private const int MaxPlacementUndoEntries = 20;

    private readonly object _stateGate = new();
    private readonly Dictionary<IntPtr, PreLatchState> _preLatchStates = [];
    private readonly Dictionary<IntPtr, PendingPreDragSnapshot> _pendingPreDrag = [];
    private readonly List<PlacementUndoEntry> _placementUndoStack = [];
    private int _placementUndoSuppressDepth;

    /// <summary>Optional soft spatial memory (wired from <see cref="AppServices"/>).</summary>
    public SpatialMemoryService? SpatialMemory { get; set; }

    public enum PlacementMode
    {
        WorkArea,
        FullMonitor,
    }

    public bool HasPreLatchState(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        lock (_stateGate)
        {
            return _preLatchStates.ContainsKey(root);
        }
    }

    public void SetPendingPreDragBounds(IntPtr hwnd, RegionRect visibleBounds, uint dpi)
    {
        if (hwnd == IntPtr.Zero || visibleBounds.Width <= 0 || visibleBounds.Height <= 0)
        {
            return;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        lock (_stateGate)
        {
            _pendingPreDrag[root] = new PendingPreDragSnapshot(visibleBounds, dpi == 0 ? 96u : dpi);
        }
    }

    public void ClearPendingPreDragBounds(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        lock (_stateGate)
        {
            _pendingPreDrag.Remove(root);
        }
    }

    public void ClearPreLatchState(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        PreLatchState? state;
        lock (_stateGate)
        {
            _preLatchStates.Remove(root, out state);
        }

        if (state is not null)
        {
            RestoreCornerPreference(root, state);
        }
    }

    /// <summary>
    /// How Win11 DWM corners should look while a window is latched.
    /// Zone-fill uses square edges; centered / partial placements keep the app default.
    /// </summary>
    public enum LatchedCornerStyle
    {
        Square,
        Preserve,
    }

    /// <summary>
    /// Forces square Win11 corners for a zone-filling latched window (soft snap / force borderless).
    /// No-ops when the window is not tracked as latched, or for Latch's own dashboard.
    /// </summary>
    public void ApplyLatchedSquareCorners(IntPtr hwnd) =>
        SyncLatchedCornerStyle(hwnd, LatchedCornerStyle.Square);

    /// <summary>
    /// Applies or restores DWM corner preference for a latched window.
    /// </summary>
    public void SyncLatchedCornerStyle(IntPtr hwnd, LatchedCornerStyle style)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        if (IsLatchMainWindow(root))
        {
            return;
        }

        PreLatchState? state;
        lock (_stateGate)
        {
            if (!_preLatchStates.TryGetValue(root, out state))
            {
                return;
            }

            if (!state.HasSavedCornerPreference)
            {
                state.OriginalCornerPreference = WindowCornerPreference.TryGet(root, out var pref)
                    ? pref
                    : NativeMethods.DWMWCP_DEFAULT;
                state.HasSavedCornerPreference = true;
            }
        }

        switch (style)
        {
            case LatchedCornerStyle.Square:
                WindowCornerPreference.ApplySquare(root);
                break;
            case LatchedCornerStyle.Preserve:
                RestoreCornerPreference(root, state);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(style), style, null);
        }
    }

    public void NotifyWindowDestroyed(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        lock (_stateGate)
        {
            _preLatchStates.Remove(root);
            _pendingPreDrag.Remove(root);
        }
    }

    /// <summary>
    /// Captures pre-latch geometry for <paramref name="hwnd"/> if it is not already tracked as latched.
    /// Moving an already-latched window from Zone A to Zone B preserves its original pre-latch snapshot.
    /// Returns true if a new snapshot entry was created by this call.
    /// </summary>
    public bool CapturePreLatchIfNeeded(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        PendingPreDragSnapshot? preDrag = null;
        lock (_stateGate)
        {
            if (_preLatchStates.ContainsKey(root))
            {
                return false;
            }

            if (_pendingPreDrag.TryGetValue(root, out var pending))
            {
                preDrag = pending;
            }
        }

        RegionRect bounds;
        uint dpi;
        if (preDrag is { } capturedPreDrag
            && capturedPreDrag.VisibleBounds.Width > 0
            && capturedPreDrag.VisibleBounds.Height > 0)
        {
            bounds = capturedPreDrag.VisibleBounds;
            dpi = capturedPreDrag.Dpi;
        }
        else
        {
            var wasZoomed = NativeMethods.IsZoomed(root);
            if (!WindowPlacement.TryGetPreMaximizeVisibleBounds(root, out bounds)
                || bounds.Width <= 0
                || bounds.Height <= 0)
            {
                var fallbackMonitor = monitors.FromWindow(root) ?? monitors.FromCursor();
                if (fallbackMonitor is null)
                {
                    return false;
                }

                bounds = PreLatchRestoreMath.ComputeFallbackRestoreBounds(fallbackMonitor.WorkArea);
            }
            else if (wasZoomed)
            {
                var mon = monitors.FromWindow(root);
                if (mon is not null
                    && bounds.Width >= mon.WorkArea.Width - 16
                    && bounds.Height >= mon.WorkArea.Height - 16)
                {
                    bounds = PreLatchRestoreMath.ComputeFallbackRestoreBounds(mon.WorkArea);
                }
            }

            dpi = NativeMethods.GetDpiForWindow(root);
        }

        if (dpi == 0)
        {
            dpi = 96;
        }

        lock (_stateGate)
        {
            if (_preLatchStates.ContainsKey(root))
            {
                return false;
            }

            _preLatchStates[root] = new PreLatchState
            {
                Hwnd = root,
                OriginalVisibleBounds = bounds,
                OriginalDpi = dpi,
            };
            return true;
        }
    }

    /// <summary>
    /// Ensures pre-latch bounds are saved and captures original <c>GWL_STYLE</c>/<c>GWL_EXSTYLE</c>
    /// before <see cref="BorderlessForceService"/> strips caption/frame bits (only if not already saved).
    /// Returns true if a brand-new <see cref="PreLatchState"/> entry was created.
    /// </summary>
    public bool RecordOriginalStylesBeforeBorderless(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        var createdNew = CapturePreLatchIfNeeded(root);

        var currentStyle = NativeMethods.GetWindowStyle(root, NativeMethods.GWL_STYLE);
        var currentExStyle = NativeMethods.GetWindowStyle(root, NativeMethods.GWL_EXSTYLE);

        lock (_stateGate)
        {
            if (_preLatchStates.TryGetValue(root, out var state) && !state.HasSavedStyles)
            {
                state.OriginalStyle = currentStyle & ~(NativeMethods.WS_MAXIMIZE | NativeMethods.WS_MINIMIZE);
                state.OriginalExStyle = currentExStyle;
                state.HasSavedStyles = true;
            }
        }

        return createdNew;
    }

    public bool TryRestoreFromDrag(
        IntPtr hwnd,
        RegionRect currentVisible,
        BorderlessForceService? borderless = null)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        borderless?.RemovePin(root);

        PreLatchState? state;
        lock (_stateGate)
        {
            if (!_preLatchStates.Remove(root, out state))
            {
                return false;
            }
        }

        RestoreOriginalStylesIfSaved(root, state);
        RestoreCornerPreference(root, state);

        var cursorX = NativeMethods.GetCursorPos(out var pt)
            ? (double)pt.X
            : currentVisible.X + (currentVisible.Width * 0.5);

        var currentDpi = NativeMethods.GetDpiForWindow(root);
        var dpiScale = currentDpi > 0 && state.OriginalDpi > 0
            ? (double)currentDpi / state.OriginalDpi
            : 1.0;

        var monitor = monitors.FromCursor() ?? monitors.FromWindow(root);
        var area = monitor is null
            ? default
            : BorderlessForceService.LooksSoftResistant(root)
                ? monitor.Bounds
                : monitor.WorkArea;

        var target = PreLatchRestoreMath.ComputeDragUnlatchBounds(
            currentVisible,
            state.OriginalVisibleBounds,
            cursorX,
            area,
            dpiScale);

        if (Place(root, target, animate: true, recordPreLatch: false))
        {
            return true;
        }

        return BorderlessForceService.PlaceExact(root, target);
    }

    public bool TryUnlatchWindow(
        IntPtr hwnd,
        BorderlessForceService? borderless = null,
        bool allowFallbackRestore = false)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        var wasPinned = borderless?.RemovePin(root) == true;

        PreLatchState? state;
        lock (_stateGate)
        {
            _preLatchStates.Remove(root, out state);
        }

        if (state is not null)
        {
            RestoreOriginalStylesIfSaved(root, state);
            RestoreCornerPreference(root, state);

            var centerX = (int)Math.Round(state.OriginalVisibleBounds.X + (state.OriginalVisibleBounds.Width * 0.5));
            var centerY = (int)Math.Round(state.OriginalVisibleBounds.Y + (state.OriginalVisibleBounds.Height * 0.5));
            var targetMonitor = monitors.FromPoint(centerX, centerY)
                                ?? monitors.FromWindow(root)
                                ?? monitors.FromCursor();

            var area = targetMonitor is null
                ? default
                : BorderlessForceService.LooksSoftResistant(root)
                    ? targetMonitor.Bounds
                    : targetMonitor.WorkArea;

            var restored = PreLatchRestoreMath.ClampRestoredBoundsToArea(state.OriginalVisibleBounds, area);
            if (Place(root, restored, animate: true, recordPreLatch: false))
            {
                return true;
            }

            return BorderlessForceService.PlaceExact(root, restored) || wasPinned;
        }

        if (!allowFallbackRestore)
        {
            return wasPinned;
        }

        var fallbackMonitor = monitors.FromWindow(root) ?? monitors.FromCursor();
        if (fallbackMonitor is null)
        {
            return wasPinned;
        }

        var fallbackRect = PreLatchRestoreMath.ComputeFallbackRestoreBounds(fallbackMonitor.WorkArea);
        if (Place(root, fallbackRect, animate: true, recordPreLatch: false))
        {
            return true;
        }

        return BorderlessForceService.PlaceExact(root, fallbackRect) || wasPinned;
    }

    public bool TryUnlatchActiveOrPinned(
        BorderlessForceService borderless,
        IntPtr fallbackExternalHwnd,
        out string statusMessage)
    {
        var fg = NativeMethods.GetForegroundWindow();
        var fgRoot = fg != IntPtr.Zero ? WindowPlacement.GetRoot(fg) : IntPtr.Zero;

        if (fgRoot != IntPtr.Zero
            && IsSnappable(fgRoot)
            && !IsLatchMainWindow(fgRoot)
            && (borderless.IsWindowPinned(fgRoot) || HasPreLatchState(fgRoot)))
        {
            var title = TryGetTitle(fgRoot);
            if (TryUnlatchWindow(fgRoot, borderless, allowFallbackRestore: false))
            {
                statusMessage = FormatUnlatchedMessage(title);
                return true;
            }
        }

        var extRoot = fallbackExternalHwnd != IntPtr.Zero
            ? WindowPlacement.GetRoot(fallbackExternalHwnd)
            : IntPtr.Zero;
        if (extRoot != IntPtr.Zero
            && NativeMethods.IsWindow(extRoot)
            && (borderless.IsWindowPinned(extRoot) || HasPreLatchState(extRoot)))
        {
            var title = TryGetTitle(extRoot);
            if (TryUnlatchWindow(extRoot, borderless, allowFallbackRestore: false))
            {
                statusMessage = FormatUnlatchedMessage(title);
                return true;
            }
        }

        if (borderless.IsPinned)
        {
            var pinnedHwnd = borderless.PinnedHwnd;
            var pinnedTitle = pinnedHwnd.HasValue ? TryGetTitle(pinnedHwnd.Value) : string.Empty;
            borderless.UnpinAndRestoreAll();
            statusMessage = FormatUnlatchedMessage(pinnedTitle);
            return true;
        }

        if (fgRoot != IntPtr.Zero && IsLatchMainWindow(fgRoot) && HasPreLatchState(fgRoot))
        {
            var title = TryGetTitle(fgRoot);
            if (TryUnlatchWindow(fgRoot, borderless, allowFallbackRestore: false))
            {
                statusMessage = FormatUnlatchedMessage(title);
                return true;
            }
        }

        if (fgRoot != IntPtr.Zero
            && IsSnappable(fgRoot)
            && !IsLatchMainWindow(fgRoot)
            && IsWindowMatchingAnyActiveZone(fgRoot))
        {
            var title = TryGetTitle(fgRoot);
            if (TryUnlatchWindow(fgRoot, borderless, allowFallbackRestore: true))
            {
                statusMessage = FormatUnlatchedMessage(title);
                return true;
            }
        }

        statusMessage = "Window is already unlatched.";
        return false;
    }

    private bool IsWindowMatchingAnyActiveZone(IntPtr root)
    {
        var mon = monitors.FromWindow(root);
        if (mon is null || !WindowPlacement.TryGetVisibleBounds(root, out var visBounds))
        {
            return false;
        }

        var layout = layouts.GetActive(mon.Key, mon.WorkArea);
        var leaves = RegionGeometry.Flatten(layout, mon.WorkArea);
        var gap = config.General.ZoneGapPx;
        foreach (var rawLeaf in leaves)
        {
            var gapped = RegionGeometry.ApplyGap(rawLeaf, gap);
            if (WindowPlacement.RectApproximatelyEquals(visBounds, gapped, tolerance: 22)
                || WindowPlacement.RectApproximatelyEquals(visBounds, rawLeaf, tolerance: 22))
            {
                return true;
            }
        }

        return false;
    }

    private static string FormatUnlatchedMessage(string? title) =>
        string.IsNullOrWhiteSpace(title) ? "Unlatched window." : $"Unlatched “{title}”.";

    private static void RestoreOriginalStylesIfSaved(IntPtr root, PreLatchState state)
    {
        if (!state.HasSavedStyles || root == IntPtr.Zero || !NativeMethods.IsWindow(root))
        {
            return;
        }

        var currentStyle = NativeMethods.GetWindowStyle(root, NativeMethods.GWL_STYLE);
        var restoredStyle = (currentStyle & ~RestoredStyleMask & ~(NativeMethods.WS_MAXIMIZE | NativeMethods.WS_MINIMIZE))
                            | (state.OriginalStyle & RestoredStyleMask)
                            | NativeMethods.WS_VISIBLE;
        NativeMethods.SetWindowStyle(root, NativeMethods.GWL_STYLE, restoredStyle);

        var currentEx = NativeMethods.GetWindowStyle(root, NativeMethods.GWL_EXSTYLE);
        var restoredEx = (currentEx & ~RestoredExStyleMask)
                         | (state.OriginalExStyle & RestoredExStyleMask);
        NativeMethods.SetWindowStyle(root, NativeMethods.GWL_EXSTYLE, restoredEx);

        var zOrder = (state.OriginalExStyle & NativeMethods.WS_EX_TOPMOST) != 0
            ? (IntPtr)NativeMethods.HWND_TOPMOST
            : (IntPtr)NativeMethods.HWND_NOTOPMOST;

        NativeMethods.SetWindowPos(
            root,
            zOrder,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE
            | NativeMethods.SWP_FRAMECHANGED);
    }

    public IntPtr ResolveTargetHwnd(IntPtr fallbackExternalHwnd = default)
    {
        var fg = NativeMethods.GetForegroundWindow();
        if (IsSnappable(fg))
        {
            return WindowPlacement.GetRoot(fg);
        }

        if (fallbackExternalHwnd != IntPtr.Zero && IsSnappable(fallbackExternalHwnd))
        {
            return WindowPlacement.GetRoot(fallbackExternalHwnd);
        }

        return IntPtr.Zero;
    }

    public bool TrySnapForegroundToCursorRegion(IntPtr fallbackExternalHwnd = default)
    {
        var hwnd = ResolveTargetHwnd(fallbackExternalHwnd);
        return TrySnapToPointRegion(hwnd, useCursor: fgIsExternal(), PlacementMode.WorkArea);

        bool fgIsExternal()
        {
            var fg = NativeMethods.GetForegroundWindow();
            return fg != IntPtr.Zero && WindowPlacement.GetRoot(fg) == hwnd;
        }
    }

    public bool TrySnapWindowToZoneIndex(
        IntPtr hwnd,
        int zoneIndex,
        MonitorInfoDto? monitorOverride = null,
        PlacementMode mode = PlacementMode.WorkArea)
    {
        hwnd = WindowPlacement.GetRoot(hwnd);
        if (!IsSnappable(hwnd) || zoneIndex < 0)
        {
            return false;
        }

        var monitor = monitorOverride ?? monitors.FromWindow(hwnd) ?? monitors.FromCursor();
        if (monitor is null)
        {
            return false;
        }

        // Games / borderless: zone geometry against full monitor bounds (matches Force path).
        if (mode == PlacementMode.WorkArea && BorderlessForceService.LooksSoftResistant(hwnd))
        {
            mode = PlacementMode.FullMonitor;
        }

        var area = mode == PlacementMode.FullMonitor ? monitor.Bounds : monitor.WorkArea;
        var layout = layouts.GetActive(monitor.Key, area);
        var leaves = RegionGeometry.Flatten(layout, area);
        if (leaves.Count == 0)
        {
            return false;
        }

        var clamped = Math.Clamp(zoneIndex, 0, leaves.Count - 1);
        var target = RegionGeometry.ApplyGap(leaves[clamped], mode == PlacementMode.FullMonitor ? 0 : config.General.ZoneGapPx);
        return Place(hwnd, target);
    }

    /// <summary>Soft-snap into a precomputed leaf bounds (e.g. same-horizon seam span).</summary>
    public bool TrySnapToRegionRect(
        IntPtr hwnd,
        RegionRect target,
        MonitorInfoDto? monitorOverride = null,
        PlacementMode mode = PlacementMode.WorkArea)
    {
        hwnd = WindowPlacement.GetRoot(hwnd);
        if (!IsSnappable(hwnd))
        {
            return false;
        }

        if (mode == PlacementMode.WorkArea && BorderlessForceService.LooksSoftResistant(hwnd))
        {
            mode = PlacementMode.FullMonitor;
        }

        var gap = mode == PlacementMode.FullMonitor ? 0 : config.General.ZoneGapPx;
        var placement = RegionGeometry.ApplyGap(target, gap);
        return Place(hwnd, placement);
    }

    /// <summary>
    /// Move the focused snappable window one Latch zone in <paramref name="direction"/> (Win+Arrow).
    /// </summary>
    public bool TryMoveFocusedInDirection(
        ZoneNavDirection direction,
        BorderlessForceService borderless,
        IntPtr fallbackExternalHwnd = default)
    {
        var hwnd = ResolveTargetHwnd(fallbackExternalHwnd);
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        hwnd = WindowPlacement.GetRoot(hwnd);
        var monitor = monitors.FromWindow(hwnd) ?? monitors.FromCursor();
        if (monitor is null)
        {
            return false;
        }

        // Soft-resistant games use full monitor bounds; normal apps use work area.
        var resistant = BorderlessForceService.LooksSoftResistant(hwnd);
        var area = resistant ? monitor.Bounds : monitor.WorkArea;
        var layout = layouts.GetActive(monitor.Key, area);
        var leaves = RegionGeometry.Flatten(layout, area);
        if (leaves.Count == 0)
        {
            return false;
        }

        int fromIndex;
        var hasCenter = WindowPlacement.TryGetCenter(hwnd, out var cx, out var cy);
        if (hasCenter)
        {
            fromIndex = ZoneNavigation.IndexContainingPoint(leaves, cx, cy);
        }
        else
        {
            fromIndex = -1;
        }

        var wasFreeFloating = fromIndex < 0;
        if (fromIndex < 0)
        {
            fromIndex = 0;
        }

        int toIndex;
        if (wasFreeFloating
            && hasCenter
            && config.General.SoftSpatialMemory
            && SpatialMemory is not null)
        {
            var preferred = SpatialMemory.TryGetPreferredZone(hwnd, monitor.Key, layout.Name);
            if (preferred is int pref
                && pref >= 0
                && pref < leaves.Count
                && IsPointTowardZone(cx, cy, leaves[pref], direction))
            {
                toIndex = pref;
            }
            else
            {
                toIndex = ZoneNavigation.FindNeighborIndex(leaves, fromIndex, direction);
            }
        }
        else
        {
            toIndex = ZoneNavigation.FindNeighborIndex(leaves, fromIndex, direction);
        }

        if (toIndex < 0)
        {
            // Already in an outer zone — continue onto the adjacent display.
            return !wasFreeFloating
                   && TryMoveToAdjacentMonitor(hwnd, monitor, leaves, fromIndex, direction, borderless, resistant);
        }

        if (config.General.PreferEmptyZones)
        {
            var occupied = CollectOccupiedZoneIndices(leaves, excludeHwnd: hwnd);
            if (!(wasFreeFloating && !occupied.Contains(toIndex)))
            {
                toIndex = ZoneOccupancy.FindNeighborPreferEmpty(leaves, fromIndex, direction, occupied);
            }

            if (toIndex < 0)
            {
                return false;
            }
        }

        var snapped = TrySnapOrForceToZoneIndex(hwnd, toIndex, borderless, monitor);
        if (snapped)
        {
            SpatialMemory?.Remember(hwnd, monitor.Key, toIndex, layout.Name);
        }

        return snapped;
    }

    /// <summary>
    /// Win+Arrow past the last zone on this display: land in the overlapping zone on the next monitor.
    /// </summary>
    private bool TryMoveToAdjacentMonitor(
        IntPtr hwnd,
        MonitorInfoDto current,
        IReadOnlyList<RegionRect> fromLeaves,
        int fromIndex,
        ZoneNavDirection direction,
        BorderlessForceService borderless,
        bool resistant)
    {
        if (fromIndex < 0 || fromIndex >= fromLeaves.Count)
        {
            return false;
        }

        var physical = monitors.GetMonitors().ToList();
        var fromMonitorIndex = physical.FindIndex(m =>
            string.Equals(m.Key, current.Key, StringComparison.OrdinalIgnoreCase));
        if (fromMonitorIndex < 0)
        {
            return false;
        }

        var bounds = physical.Select(m => m.Bounds).ToList();
        var adjacentIndex = MonitorArrangement.FindAdjacentIndex(bounds, fromMonitorIndex, direction);
        if (adjacentIndex < 0)
        {
            return false;
        }

        var target = physical[adjacentIndex];
        var toArea = resistant ? target.Bounds : target.WorkArea;
        var toLayout = layouts.GetActive(target.Key, toArea);
        var toLeaves = RegionGeometry.Flatten(toLayout, toArea);
        if (toLeaves.Count == 0)
        {
            return false;
        }

        var entry = ZoneNavigation.FindEntryIndex(fromLeaves[fromIndex], toLeaves, direction);
        if (entry < 0)
        {
            return false;
        }

        var snapped = TrySnapOrForceToZoneIndex(hwnd, entry, borderless, target);
        if (snapped)
        {
            SpatialMemory?.Remember(hwnd, target.Key, entry, toLayout.Name);
        }

        return snapped;
    }

    /// <summary>When a window vacates a zone, optionally slide one seam-adjacent neighbor into it.</summary>
    public bool TryPackTowardVacatedWindow(IntPtr vacatedHwnd, BorderlessForceService borderless)
    {
        if (!config.General.PackOnVacate)
        {
            return false;
        }

        vacatedHwnd = WindowPlacement.GetRoot(vacatedHwnd);
        int cx;
        int cy;
        if (WindowPlacement.TryGetCenter(vacatedHwnd, out cx, out cy))
        {
            // ok
        }
        else if (WindowPlacement.TryGetVisibleBounds(vacatedHwnd, out var bounds))
        {
            cx = (int)(bounds.X + bounds.Width / 2);
            cy = (int)(bounds.Y + bounds.Height / 2);
        }
        else
        {
            return false;
        }

        var monitor = monitors.FromPoint(cx, cy) ?? monitors.FromWindow(vacatedHwnd);
        if (monitor is null)
        {
            return false;
        }

        var resistant = BorderlessForceService.LooksSoftResistant(vacatedHwnd);
        var area = resistant ? monitor.Bounds : monitor.WorkArea;
        var layout = layouts.GetActive(monitor.Key, area);
        var leaves = RegionGeometry.Flatten(layout, area);
        if (leaves.Count == 0)
        {
            return false;
        }

        var vacatedZone = ZoneNavigation.IndexContainingPoint(leaves, cx, cy);
        if (vacatedZone < 0)
        {
            return false;
        }

        // Find a window whose center is in a seam-adjacent zone; move it into the vacated zone.
        IntPtr donor = IntPtr.Zero;
        var donorZone = -1;
        foreach (var win in GetOpenSnappableWindows())
        {
            if (win.Hwnd == vacatedHwnd || IsLatchMainWindow(win.Hwnd))
            {
                continue;
            }

            if (!WindowPlacement.TryGetCenter(win.Hwnd, out var wx, out var wy))
            {
                continue;
            }

            var z = ZoneNavigation.IndexContainingPoint(leaves, wx, wy);
            if (z < 0 || z == vacatedZone)
            {
                continue;
            }

            if (!ZoneOccupancySharesEdge(leaves[vacatedZone], leaves[z]))
            {
                continue;
            }

            donor = win.Hwnd;
            donorZone = z;
            break;
        }

        if (donor == IntPtr.Zero || donorZone < 0)
        {
            return false;
        }

        return TrySnapOrForceToZoneIndex(donor, vacatedZone, borderless, monitor);
    }

    public HashSet<int> CollectOccupiedZoneIndices(IReadOnlyList<RegionRect> leaves, IntPtr excludeHwnd)
    {
        excludeHwnd = WindowPlacement.GetRoot(excludeHwnd);
        var centers = new List<(double X, double Y)>();
        var seen = new HashSet<IntPtr>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            var root = WindowPlacement.GetRoot(hwnd);
            if (!seen.Add(root)
                || root == excludeHwnd
                || IsLatchMainWindow(root)
                || NativeMethods.IsIconic(root)
                || !IsSnappable(root)
                || string.IsNullOrWhiteSpace(TryGetTitle(root)))
            {
                return true;
            }

            if (WindowPlacement.TryGetCenter(root, out var x, out var y))
            {
                centers.Add((x, y));
            }

            return true;
        }, IntPtr.Zero);

        return ZoneOccupancy.BuildOccupiedSet(leaves, centers);
    }

    private static bool IsPointTowardZone(double x, double y, RegionRect zone, ZoneNavDirection direction)
    {
        var cx = zone.X + zone.Width / 2;
        var cy = zone.Y + zone.Height / 2;
        return direction switch
        {
            ZoneNavDirection.Left => cx < x - 0.5,
            ZoneNavDirection.Right => cx > x + 0.5,
            ZoneNavDirection.Up => cy < y - 0.5,
            ZoneNavDirection.Down => cy > y + 0.5,
            _ => false,
        };
    }

    private static bool ZoneOccupancySharesEdge(RegionRect a, RegionRect b)
    {
        const double tol = 12;
        var vertical =
            (Math.Abs(a.Right - b.X) <= tol || Math.Abs(b.Right - a.X) <= tol)
            && a.Y < b.Bottom - 0.5 && b.Y < a.Bottom - 0.5;
        if (vertical)
        {
            return true;
        }

        return (Math.Abs(a.Bottom - b.Y) <= tol || Math.Abs(b.Bottom - a.Y) <= tol)
               && a.X < b.Right - 0.5 && b.X < a.Right - 0.5;
    }

    /// <summary>
    /// Soft-snap (or Force Borderless) into an arbitrary visible rect — used for same-horizon seam spans.
    /// </summary>
    public bool TrySnapOrForceToRegionRect(
        IntPtr hwnd,
        RegionRect visibleTarget,
        BorderlessForceService borderless,
        MonitorInfoDto? monitorOverride = null,
        TimeSpan? forceDuration = null)
    {
        hwnd = WindowPlacement.GetRoot(hwnd);
        if (!IsSnappable(hwnd) || visibleTarget.Width <= 0 || visibleTarget.Height <= 0)
        {
            return false;
        }

        var gap = monitorOverride is null
            ? config.General.ZoneGapPx
            : config.General.ZoneGapPx;
        var target = RegionGeometry.ApplyGap(visibleTarget, gap);

        if (IsLatchMainWindow(hwnd))
        {
            return Place(hwnd, target);
        }

        var createdPreLatch = CapturePreLatchIfNeeded(hwnd);
        var resistant = BorderlessForceService.LooksSoftResistant(hwnd) || borderless.IsWindowPinned(hwnd);
        if (!resistant && TryPlaceInZoneOrCenterIfConstrained(hwnd, target))
        {
            return true;
        }

        if (borderless.TryForceToRect(hwnd, target, forceDuration))
        {
            return true;
        }

        if (createdPreLatch)
        {
            ClearPreLatchState(hwnd);
        }

        return false;
    }

    /// <summary>
    /// Soft-snap when the window accepts SetWindowPos; otherwise Force Borderless into the zone.
    /// Latch's own MainWindow stays Soft-only (Force strips chrome).
    /// </summary>
    public bool TrySnapOrForceToZoneIndex(
        IntPtr hwnd,
        int zoneIndex,
        BorderlessForceService borderless,
        MonitorInfoDto? monitorOverride = null,
        TimeSpan? forceDuration = null)
    {
        hwnd = WindowPlacement.GetRoot(hwnd);
        if (!IsSnappable(hwnd) || zoneIndex < 0)
        {
            return false;
        }

        if (IsLatchMainWindow(hwnd))
        {
            return TrySnapWindowToZoneIndex(hwnd, zoneIndex, monitorOverride);
        }

        var createdPreLatch = CapturePreLatchIfNeeded(hwnd);
        var resistant = BorderlessForceService.LooksSoftResistant(hwnd) || borderless.IsWindowPinned(hwnd);
        if (!resistant
            && TryResolveZonePlacement(hwnd, zoneIndex, monitorOverride, out var zoneTarget)
            && TryPlaceInZoneOrCenterIfConstrained(hwnd, zoneTarget))
        {
            RememberSpatialAfterZoneSnap(hwnd, zoneIndex, monitorOverride);
            return true;
        }

        if (borderless.TryForceWindow(hwnd, forceDuration, zoneIndex, monitorOverride))
        {
            RememberSpatialAfterZoneSnap(hwnd, zoneIndex, monitorOverride);
            return true;
        }

        if (createdPreLatch)
        {
            ClearPreLatchState(hwnd);
        }

        return false;
    }

    private void RememberSpatialAfterZoneSnap(IntPtr hwnd, int zoneIndex, MonitorInfoDto? monitorOverride)
    {
        var monitor = monitorOverride ?? monitors.FromWindow(hwnd) ?? monitors.FromCursor();
        if (monitor is null)
        {
            return;
        }

        var resistant = BorderlessForceService.LooksSoftResistant(hwnd);
        var area = resistant ? monitor.Bounds : monitor.WorkArea;
        var layout = layouts.GetActive(monitor.Key, area);
        SpatialMemory?.Remember(hwnd, monitor.Key, zoneIndex, layout.Name);
    }

    /// <summary>
    /// Predict fill-vs-center placement for drag overlay without mutating the window.
    /// Soft-resistant windows are assumed to fill; thick-frame windows are assumed to fill;
    /// otherwise the current size is centered in the zone. Drop still uses the real size probe.
    /// </summary>
    public RegionRect PredictSoftPlacementRect(IntPtr hwnd, RegionRect zoneTarget)
    {
        hwnd = WindowPlacement.GetRoot(hwnd);
        if (hwnd == IntPtr.Zero || zoneTarget.Width <= 0 || zoneTarget.Height <= 0)
        {
            return zoneTarget;
        }

        if (BorderlessForceService.LooksSoftResistant(hwnd))
        {
            return zoneTarget;
        }

        if (!WindowPlacement.TryGetVisibleBounds(hwnd, out var current))
        {
            return zoneTarget;
        }

        if (ApproximatelyFillsZone(current, zoneTarget))
        {
            return zoneTarget;
        }

        var style = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_STYLE);
        if ((style & NativeMethods.WS_THICKFRAME) != 0)
        {
            return zoneTarget;
        }

        return CenterSizeWithin(current, zoneTarget);
    }

    /// <summary>
    /// Soft-place into <paramref name="zoneTarget"/>. Probes size at the current origin first so
    /// fixed-size apps animate once to a centered rect instead of jumping to the zone corner then recentering.
    /// </summary>
    private bool TryPlaceInZoneOrCenterIfConstrained(IntPtr hwnd, RegionRect zoneTarget)
    {
        if (!WindowPlacement.TryGetVisibleBounds(hwnd, out var current))
        {
            return false;
        }

        _placementUndoSuppressDepth++;
        bool placed;
        try
        {
            // Size-probe in place (zone W×H at current X/Y). Ground truth for min/max track limits.
            var probeTarget = new RegionRect(current.X, current.Y, zoneTarget.Width, zoneTarget.Height);
            if (!Place(
                    hwnd,
                    probeTarget,
                    animate: false,
                    cornerStyle: LatchedCornerStyle.Preserve,
                    requireExactBounds: false,
                    recordUndo: false))
            {
                return false;
            }

            if (!WindowPlacement.TryGetVisibleBounds(hwnd, out var probed))
            {
                return false;
            }

            if (ApproximatelyFillsZone(probed, zoneTarget))
            {
                placed = Place(
                    hwnd,
                    zoneTarget,
                    animate: true,
                    cornerStyle: LatchedCornerStyle.Square,
                    recordUndo: false);
            }
            else
            {
                var centered = CenterSizeWithin(probed, zoneTarget);
                placed = Place(
                    hwnd,
                    centered,
                    animate: true,
                    cornerStyle: LatchedCornerStyle.Preserve,
                    recordUndo: false);
            }
        }
        finally
        {
            _placementUndoSuppressDepth = Math.Max(0, _placementUndoSuppressDepth - 1);
        }

        if (placed)
        {
            RememberPlacementForUndo(hwnd, current);
        }

        return placed;
    }

    /// <summary>Push current visible bounds so a later Latch placement can be undone.</summary>
    public void RememberPlacementForUndo(IntPtr hwnd, RegionRect? beforeVisible = null)
    {
        hwnd = WindowPlacement.GetRoot(hwnd);
        if (hwnd == IntPtr.Zero || _placementUndoSuppressDepth > 0)
        {
            return;
        }

        if (beforeVisible is null)
        {
            if (!WindowPlacement.TryGetVisibleBounds(hwnd, out var visible))
            {
                return;
            }

            beforeVisible = visible;
        }

        lock (_stateGate)
        {
            _placementUndoStack.Add(new PlacementUndoEntry(hwnd, beforeVisible.Value));
            while (_placementUndoStack.Count > MaxPlacementUndoEntries)
            {
                _placementUndoStack.RemoveAt(0);
            }
        }
    }

    public bool TryUndoLastPlacement()
    {
        while (true)
        {
            PlacementUndoEntry entry;
            lock (_stateGate)
            {
                if (_placementUndoStack.Count == 0)
                {
                    return false;
                }

                entry = _placementUndoStack[^1];
                _placementUndoStack.RemoveAt(_placementUndoStack.Count - 1);
            }

            if (!NativeMethods.IsWindow(entry.Hwnd))
            {
                continue;
            }

            _placementUndoSuppressDepth++;
            try
            {
                return Place(
                    entry.Hwnd,
                    entry.BeforeVisibleBounds,
                    animate: true,
                    recordPreLatch: false,
                    cornerStyle: LatchedCornerStyle.Preserve,
                    requireExactBounds: false,
                    recordUndo: false);
            }
            finally
            {
                _placementUndoSuppressDepth = Math.Max(0, _placementUndoSuppressDepth - 1);
            }
        }
    }

    private bool TryResolveZonePlacement(
        IntPtr hwnd,
        int zoneIndex,
        MonitorInfoDto? monitorOverride,
        out RegionRect zoneTarget)
    {
        zoneTarget = default;
        var monitor = monitorOverride ?? monitors.FromWindow(hwnd) ?? monitors.FromCursor();
        if (monitor is null)
        {
            return false;
        }

        var mode = BorderlessForceService.LooksSoftResistant(hwnd)
            ? PlacementMode.FullMonitor
            : PlacementMode.WorkArea;
        var area = mode == PlacementMode.FullMonitor ? monitor.Bounds : monitor.WorkArea;
        var layout = layouts.GetActive(monitor.Key, area);
        var leaves = RegionGeometry.Flatten(layout, area);
        if (leaves.Count == 0)
        {
            return false;
        }

        var clamped = Math.Clamp(zoneIndex, 0, leaves.Count - 1);
        zoneTarget = RegionGeometry.ApplyGap(
            leaves[clamped],
            mode == PlacementMode.FullMonitor ? 0 : config.General.ZoneGapPx);
        return zoneTarget.Width > 0 && zoneTarget.Height > 0;
    }

    private static bool ApproximatelyFillsZone(
        RegionRect placed,
        RegionRect zone,
        double tolerancePx = 24)
    {
        return Math.Abs(placed.Width - zone.Width) <= tolerancePx
               && Math.Abs(placed.Height - zone.Height) <= tolerancePx;
    }

    private static RegionRect CenterSizeWithin(RegionRect sized, RegionRect container)
    {
        var width = Math.Min(sized.Width, container.Width);
        var height = Math.Min(sized.Height, container.Height);
        return new RegionRect(
            container.X + ((container.Width - width) / 2),
            container.Y + ((container.Height - height) / 2),
            width,
            height);
    }

    public bool TryCenterFocused(IntPtr fallbackExternalHwnd = default)
    {
        var hwnd = ResolveTargetHwnd(fallbackExternalHwnd);
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        hwnd = WindowPlacement.GetRoot(hwnd);
        var monitor = monitors.FromWindow(hwnd) ?? monitors.FromCursor();
        if (monitor is null)
        {
            return false;
        }

        var resistant = BorderlessForceService.LooksSoftResistant(hwnd);
        var area = resistant ? monitor.Bounds : monitor.WorkArea;
        var layout = layouts.GetActive(monitor.Key, area);
        var leaves = RegionGeometry.Flatten(layout, area);
        RegionRect targetArea = area;
        if (leaves.Count > 0 && WindowPlacement.TryGetCenter(hwnd, out var cx, out var cy))
        {
            var zone = ZoneNavigation.IndexContainingPoint(leaves, cx, cy);
            if (zone >= 0)
            {
                targetArea = leaves[zone];
            }
        }

        if (!WindowPlacement.TryGetVisibleBounds(hwnd, out var current))
        {
            return false;
        }

        var gap = resistant ? 0 : config.General.ZoneGapPx;
        var container = RegionGeometry.ApplyGap(targetArea, gap);
        var width = Math.Min(current.Width, container.Width);
        var height = Math.Min(current.Height, container.Height);
        var centered = new RegionRect(
            container.X + (container.Width - width) / 2,
            container.Y + (container.Height - height) / 2,
            width,
            height);
        // Centered in the zone — keep the window's default/rounded corners.
        return Place(hwnd, centered, cornerStyle: LatchedCornerStyle.Preserve);
    }

    public bool TryExpandFocused(BorderlessForceService borderless, IntPtr fallbackExternalHwnd = default)
    {
        if (!TryResolveFocusedZoneContext(fallbackExternalHwnd, out var hwnd, out var monitor, out var leaves, out var fromIndex, out _))
        {
            return false;
        }

        var neighbor = ZoneNavigation.FindBestSeamNeighborIndex(leaves, fromIndex);
        if (neighbor < 0)
        {
            return false;
        }

        var union = ZoneNavigation.Union(leaves[fromIndex], leaves[neighbor]);
        return TrySnapOrForceToRegionRect(hwnd, union, borderless, monitor);
    }

    public bool TryContractFocused(BorderlessForceService borderless, IntPtr fallbackExternalHwnd = default)
    {
        if (!TryResolveFocusedZoneContext(fallbackExternalHwnd, out var hwnd, out var monitor, out var leaves, out var fromIndex, out var currentBounds))
        {
            return false;
        }

        var covered = ZoneNavigation.IndicesCoveredByBounds(leaves, currentBounds);
        if (covered.Count <= 1)
        {
            // Already a single zone — nothing to contract.
            return TrySnapOrForceToZoneIndex(hwnd, fromIndex, borderless, monitor);
        }

        // Shrink to the leaf containing the window center.
        return TrySnapOrForceToZoneIndex(hwnd, fromIndex, borderless, monitor);
    }

    public bool TrySwapWithNeighbor(BorderlessForceService borderless, IntPtr fallbackExternalHwnd = default)
    {
        if (!TryResolveFocusedZoneContext(fallbackExternalHwnd, out var hwnd, out var monitor, out var leaves, out var fromIndex, out _))
        {
            return false;
        }

        var neighbor = ZoneNavigation.FindBestSeamNeighborIndex(leaves, fromIndex);
        if (neighbor < 0)
        {
            return false;
        }

        var other = FindWindowInZone(monitor, leaves, neighbor, exclude: hwnd);
        if (other == IntPtr.Zero)
        {
            return TrySnapOrForceToZoneIndex(hwnd, neighbor, borderless, monitor);
        }

        var fromRect = leaves[fromIndex];
        var toRect = leaves[neighbor];
        var movedOther = TrySnapOrForceToRegionRect(other, fromRect, borderless, monitor);
        var movedSelf = TrySnapOrForceToRegionRect(hwnd, toRect, borderless, monitor);
        return movedSelf || movedOther;
    }

    public bool TryCycleFocusInZone(IntPtr fallbackExternalHwnd = default)
    {
        if (!TryResolveFocusedZoneContext(fallbackExternalHwnd, out var hwnd, out var monitor, out var leaves, out var fromIndex, out _))
        {
            return false;
        }

        var occupants = new List<IntPtr>();
        foreach (var info in GetOpenSnappableWindows())
        {
            if (info.Monitor is null
                || !string.Equals(info.Monitor.Key, monitor.Key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!WindowPlacement.TryGetCenter(info.Hwnd, out var cx, out var cy))
            {
                continue;
            }

            if (ZoneNavigation.IndexContainingPoint(leaves, cx, cy) == fromIndex)
            {
                occupants.Add(info.Hwnd);
            }
        }

        if (occupants.Count <= 1)
        {
            return false;
        }

        var idx = occupants.FindIndex(h => h == hwnd);
        var next = occupants[(idx + 1 + occupants.Count) % occupants.Count];
        NativeMethods.SetForegroundWindow(next);
        return true;
    }

    public bool TryThrowToMonitor(int direction, BorderlessForceService borderless, IntPtr fallbackExternalHwnd = default)
    {
        var hwnd = ResolveTargetHwnd(fallbackExternalHwnd);
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        hwnd = WindowPlacement.GetRoot(hwnd);
        var all = monitors.GetMonitors()
            .OrderBy(m => m.Bounds.X)
            .ThenBy(m => m.Bounds.Y)
            .ToList();
        if (all.Count < 2)
        {
            return false;
        }

        var current = monitors.FromWindow(hwnd) ?? monitors.FromCursor();
        if (current is null)
        {
            return false;
        }

        var curIdx = all.FindIndex(m => string.Equals(m.Key, current.Key, StringComparison.OrdinalIgnoreCase));
        if (curIdx < 0)
        {
            curIdx = 0;
        }

        var step = direction < 0 ? -1 : 1;
        var nextIdx = (curIdx + step + all.Count) % all.Count;
        var targetMonitor = all[nextIdx];

        var resistant = BorderlessForceService.LooksSoftResistant(hwnd);
        var fromArea = resistant ? current.Bounds : current.WorkArea;
        var toArea = resistant ? targetMonitor.Bounds : targetMonitor.WorkArea;
        var fromLeaves = RegionGeometry.Flatten(layouts.GetActive(current.Key, fromArea), fromArea);
        var toLeaves = RegionGeometry.Flatten(layouts.GetActive(targetMonitor.Key, toArea), toArea);

        var zoneIndex = 0;
        if (fromLeaves.Count > 0 && WindowPlacement.TryGetCenter(hwnd, out var cx, out var cy))
        {
            var found = ZoneNavigation.IndexContainingPoint(fromLeaves, cx, cy);
            if (found >= 0)
            {
                zoneIndex = found;
            }
        }

        if (toLeaves.Count == 0)
        {
            return Place(hwnd, toArea);
        }

        var clamped = Math.Clamp(zoneIndex, 0, toLeaves.Count - 1);
        return TrySnapOrForceToZoneIndex(hwnd, clamped, borderless, targetMonitor);
    }

    public int TryTileAllOnMonitor(MonitorInfoDto? targetMonitor, BorderlessForceService borderless)
    {
        var monitor = targetMonitor ?? monitors.FromCursor() ?? monitors.GetMonitors().FirstOrDefault();
        if (monitor is null)
        {
            return 0;
        }

        var area = monitor.WorkArea;
        var layout = layouts.GetActive(monitor.Key, area);
        var leaves = RegionGeometry.Flatten(layout, area);
        if (leaves.Count == 0)
        {
            return 0;
        }

        var windows = GetOpenSnappableWindows()
            .Where(w => w.Monitor is not null
                        && string.Equals(w.Monitor.Key, monitor.Key, StringComparison.OrdinalIgnoreCase)
                        && !IsLatchMainWindow(w.Hwnd))
            .Take(leaves.Count)
            .ToList();

        var placed = 0;
        for (var i = 0; i < windows.Count; i++)
        {
            if (TrySnapOrForceToZoneIndex(windows[i].Hwnd, i, borderless, monitor))
            {
                placed++;
            }
        }

        return placed;
    }

    public bool TryToggleAlwaysOnTop(IntPtr fallbackExternalHwnd = default)
    {
        var hwnd = ResolveTargetHwnd(fallbackExternalHwnd);
        if (hwnd == IntPtr.Zero || IsLatchMainWindow(hwnd))
        {
            return false;
        }

        hwnd = WindowPlacement.GetRoot(hwnd);
        var ex = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_EXSTYLE);
        var isTop = (ex & NativeMethods.WS_EX_TOPMOST) != 0;
        var insertAfter = (IntPtr)(isTop ? NativeMethods.HWND_NOTOPMOST : NativeMethods.HWND_TOPMOST);
        return NativeMethods.SetWindowPos(
            hwnd,
            insertAfter,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    public bool TryAdjustOpacity(int delta, IntPtr fallbackExternalHwnd = default)
    {
        var hwnd = ResolveTargetHwnd(fallbackExternalHwnd);
        if (hwnd == IntPtr.Zero || IsLatchMainWindow(hwnd))
        {
            return false;
        }

        hwnd = WindowPlacement.GetRoot(hwnd);
        var ex = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_EXSTYLE);
        if ((ex & NativeMethods.WS_EX_LAYERED) == 0)
        {
            NativeMethods.SetWindowStyle(hwnd, NativeMethods.GWL_EXSTYLE, ex | NativeMethods.WS_EX_LAYERED);
        }

        byte alpha = 255;
        if (NativeMethods.GetLayeredWindowAttributes(hwnd, out _, out var current, out var flags)
            && (flags & NativeMethods.LWA_ALPHA) != 0)
        {
            alpha = current;
        }

        var next = Math.Clamp(alpha + delta, 40, 255);
        return NativeMethods.SetLayeredWindowAttributes(hwnd, 0, (byte)next, NativeMethods.LWA_ALPHA);
    }

    private bool TryResolveFocusedZoneContext(
        IntPtr fallbackExternalHwnd,
        out IntPtr hwnd,
        out MonitorInfoDto monitor,
        out IReadOnlyList<RegionRect> leaves,
        out int fromIndex,
        out RegionRect currentBounds)
    {
        hwnd = ResolveTargetHwnd(fallbackExternalHwnd);
        monitor = null!;
        leaves = Array.Empty<RegionRect>();
        fromIndex = -1;
        currentBounds = default;
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        hwnd = WindowPlacement.GetRoot(hwnd);
        var mon = monitors.FromWindow(hwnd) ?? monitors.FromCursor();
        if (mon is null)
        {
            return false;
        }

        monitor = mon;
        var resistant = BorderlessForceService.LooksSoftResistant(hwnd);
        var area = resistant ? monitor.Bounds : monitor.WorkArea;
        var layout = layouts.GetActive(monitor.Key, area);
        leaves = RegionGeometry.Flatten(layout, area);
        if (leaves.Count == 0)
        {
            return false;
        }

        if (!WindowPlacement.TryGetVisibleBounds(hwnd, out currentBounds))
        {
            currentBounds = area;
        }

        if (WindowPlacement.TryGetCenter(hwnd, out var cx, out var cy))
        {
            fromIndex = ZoneNavigation.IndexContainingPoint(leaves, cx, cy);
        }

        if (fromIndex < 0)
        {
            fromIndex = 0;
        }

        return true;
    }

    private IntPtr FindWindowInZone(
        MonitorInfoDto monitor,
        IReadOnlyList<RegionRect> leaves,
        int zoneIndex,
        IntPtr exclude)
    {
        foreach (var info in GetOpenSnappableWindows())
        {
            if (info.Hwnd == exclude
                || info.Monitor is null
                || !string.Equals(info.Monitor.Key, monitor.Key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!WindowPlacement.TryGetCenter(info.Hwnd, out var cx, out var cy))
            {
                continue;
            }

            if (ZoneNavigation.IndexContainingPoint(leaves, cx, cy) == zoneIndex)
            {
                return info.Hwnd;
            }
        }

        return IntPtr.Zero;
    }

    public bool TrySnapMaximizedWindow(IntPtr hwnd)
    {
        if (!config.General.SnapOnMaximize)
        {
            return false;
        }

        // Hold Alt while maximizing for a normal full-monitor maximize.
        // (Shift is the default drag-to-snap chord — do not reuse it as the escape.)
        if (NativeMethods.IsKeyDown(NativeMethods.VK_MENU))
        {
            return false;
        }

        hwnd = WindowPlacement.GetRoot(hwnd);
        if (!IsSnappable(hwnd) || !NativeMethods.IsZoomed(hwnd))
        {
            return false;
        }

        // Use window center — not cursor (which sits on the maximize button).
        // Soft-resistant games: FullMonitor geometry (taskbar must not inset the zone).
        var mode = BorderlessForceService.LooksSoftResistant(hwnd)
            ? PlacementMode.FullMonitor
            : PlacementMode.WorkArea;
        return TrySnapToPointRegion(hwnd, useCursor: false, mode);
    }

    public bool TrySnapToPointRegion(IntPtr hwnd, bool useCursor, PlacementMode mode)
    {
        hwnd = WindowPlacement.GetRoot(hwnd);
        if (!IsSnappable(hwnd))
        {
            return false;
        }

        var monitor = useCursor ? (monitors.FromCursor() ?? monitors.FromWindow(hwnd)) : monitors.FromWindow(hwnd);
        if (monitor is null)
        {
            return false;
        }

        if (mode == PlacementMode.WorkArea && BorderlessForceService.LooksSoftResistant(hwnd))
        {
            mode = PlacementMode.FullMonitor;
        }

        var area = mode == PlacementMode.FullMonitor ? monitor.Bounds : monitor.WorkArea;
        int hx;
        int hy;
        if (useCursor && NativeMethods.GetCursorPos(out var pt))
        {
            hx = pt.X;
            hy = pt.Y;
        }
        else if (WindowPlacement.TryGetCenter(hwnd, out hx, out hy))
        {
            // ok
        }
        else
        {
            hx = (int)(area.X + area.Width / 2);
            hy = (int)(area.Y + area.Height / 2);
        }

        var layout = layouts.GetActive(monitor.Key, area);
        var leaf = RegionGeometry.HitTest(layout, area, hx, hy);
        if (leaf is null)
        {
            var leaves = RegionGeometry.Flatten(layout, area);
            if (leaves.Count == 0)
            {
                return false;
            }

            leaf = leaves[0];
        }

        var target = RegionGeometry.ApplyGap(leaf.Value, mode == PlacementMode.FullMonitor ? 0 : config.General.ZoneGapPx);
        return Place(hwnd, target);
    }

    public bool Place(
        IntPtr hwnd,
        RegionRect visibleTarget,
        bool animate = true,
        bool recordPreLatch = true,
        LatchedCornerStyle cornerStyle = LatchedCornerStyle.Square,
        bool requireExactBounds = true,
        bool recordUndo = true)
    {
        if (hwnd == IntPtr.Zero || visibleTarget.Width <= 0 || visibleTarget.Height <= 0)
        {
            return false;
        }

        RegionRect? undoBefore = null;
        if (recordUndo
            && _placementUndoSuppressDepth == 0
            && WindowPlacement.TryGetVisibleBounds(hwnd, out var beforeBounds)
            && !WindowPlacement.RectApproximatelyEquals(beforeBounds, visibleTarget, tolerance: 8))
        {
            undoBefore = beforeBounds;
        }

        var createdPreLatch = recordPreLatch && CapturePreLatchIfNeeded(hwnd);

        // Borderless games often ignore interpolated SWP_ASYNCWINDOWPOS frames.
        if (BorderlessForceService.LooksSoftResistant(hwnd))
        {
            animate = false;
        }

        bool placed;
        if (animator is not null)
        {
            placed = animator.Place(hwnd, visibleTarget, animate);
        }
        else
        {
            if (NativeMethods.IsZoomed(hwnd) || NativeMethods.IsIconic(hwnd))
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
            }

            var style = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_STYLE);
            if ((style & NativeMethods.WS_MAXIMIZE) != 0)
            {
                NativeMethods.SetWindowStyle(hwnd, NativeMethods.GWL_STYLE, style & ~NativeMethods.WS_MAXIMIZE);
            }

            placed = WindowSnapAnimator.ApplyAuthoritativePlacement(hwnd, visibleTarget);
        }

        if (!placed)
        {
            if (createdPreLatch)
            {
                ClearPreLatchState(hwnd);
            }

            return false;
        }

        // Soft path: treat "SetWindowPos returned true but bounds did not move" as failure
        // so callers can escalate to Force Borderless (Marvel Rivals / Unreal Shipping, etc.).
        // Callers that handle size-locked windows themselves pass requireExactBounds: false.
        if (requireExactBounds
            && !animate
            && WindowPlacement.TryGetVisibleBounds(hwnd, out var visible)
            && !WindowPlacement.RectApproximatelyEquals(visible, visibleTarget, tolerance: 8))
        {
            if (createdPreLatch)
            {
                ClearPreLatchState(hwnd);
            }

            return false;
        }

        if (HasPreLatchState(hwnd))
        {
            SyncLatchedCornerStyle(hwnd, cornerStyle);
        }

        if (undoBefore is { } before)
        {
            RememberPlacementForUndo(hwnd, before);
        }

        return true;
    }

    private static void RestoreCornerPreference(IntPtr hwnd, PreLatchState state)
    {
        if (!state.HasSavedCornerPreference || hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return;
        }

        WindowCornerPreference.TrySet(hwnd, state.OriginalCornerPreference);
    }

    public IReadOnlyList<OpenWindowInfo> GetOpenSnappableWindows()
    {
        var result = new List<OpenWindowInfo>();
        var seen = new HashSet<IntPtr>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            var root = WindowPlacement.GetRoot(hwnd);
            if (!seen.Add(root) || !IsSnappable(root) || NativeMethods.IsIconic(root))
            {
                return true;
            }

            var title = TryGetTitle(root);
            if (string.IsNullOrWhiteSpace(title))
            {
                return true;
            }

            var exePath = ProcessPathResolver.TryGetExePath(root);
            var exe = exePath is null ? "" : Path.GetFileName(exePath);
            var mon = monitors.FromWindow(root);
            result.Add(new OpenWindowInfo(root, title, exe, mon, exePath));
            return true;
        }, IntPtr.Zero);

        return result;
    }

    public static string TryGetTitle(IntPtr hwnd)
    {
        var len = NativeMethods.GetWindowTextLength(hwnd);
        if (len <= 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(len + 2);
        var read = NativeMethods.GetWindowText(hwnd, sb, sb.Capacity);
        return read > 0 ? sb.ToString(0, read).Trim() : string.Empty;
    }

    public static bool IsSnappable(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd))
        {
            return false;
        }

        hwnd = WindowPlacement.GetRoot(hwnd);

        var style = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_STYLE);
        if ((style & NativeMethods.WS_CHILD) != 0)
        {
            return false;
        }

        var ex = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_EXSTYLE);
        if ((ex & NativeMethods.WS_EX_TOOLWINDOW) != 0 && (ex & NativeMethods.WS_EX_APPWINDOW) == 0)
        {
            return false;
        }

        if (WindowPlacement.IsCloaked(hwnd))
        {
            return false;
        }

        var sb = new StringBuilder(256);
        NativeMethods.GetClassName(hwnd, sb, sb.Capacity);
        var className = sb.ToString();
        if (IgnoredClasses.Contains(className))
        {
            return false;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid != (uint)Environment.ProcessId)
        {
            return true;
        }

        // Overlays, the region editor, the snap flyout, and helper HWNDs stay excluded.
        // The dashboard itself is a real snappable window.
        return IsLatchMainWindow(hwnd);
    }

    private static volatile IntPtr s_latchMainHwnd;

    /// <summary>
    /// Publishes (or clears) the root HWND of Latch's MainWindow so <see cref="IsLatchMainWindow"/>
    /// is lock-free and safe to call from any thread without touching WPF DispatcherObjects.
    /// </summary>
    public static void SetLatchMainWindowHwnd(IntPtr hwnd) =>
        s_latchMainHwnd = hwnd == IntPtr.Zero ? IntPtr.Zero : WindowPlacement.GetRoot(hwnd);

    /// <summary>
    /// True when <paramref name="hwnd"/> is the visible Latch dashboard (or a child of it, such as WebView2).
    /// Safe to call from any thread (UI, WinEvent callback, or background timer).
    /// </summary>
    public static bool IsLatchMainWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var mainHwnd = s_latchMainHwnd;
        if (mainHwnd == IntPtr.Zero
            || !NativeMethods.IsWindow(mainHwnd)
            || !NativeMethods.IsWindowVisible(mainHwnd))
        {
            return false;
        }

        return WindowPlacement.GetRoot(hwnd) == mainHwnd;
    }

    private sealed record PendingPreDragSnapshot(RegionRect VisibleBounds, uint Dpi);

    private sealed record PlacementUndoEntry(IntPtr Hwnd, RegionRect BeforeVisibleBounds);

    private sealed class PreLatchState
    {
        public required IntPtr Hwnd { get; init; }

        public required RegionRect OriginalVisibleBounds { get; init; }

        public required uint OriginalDpi { get; init; }

        public bool HasSavedStyles { get; set; }

        public int OriginalStyle { get; set; }

        public int OriginalExStyle { get; set; }

        public bool HasSavedCornerPreference { get; set; }

        public int OriginalCornerPreference { get; set; }
    }
}
