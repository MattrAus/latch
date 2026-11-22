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

    private readonly object _stateGate = new();
    private readonly Dictionary<IntPtr, PreLatchState> _preLatchStates = [];
    private readonly Dictionary<IntPtr, PendingPreDragSnapshot> _pendingPreDrag = [];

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
        lock (_stateGate)
        {
            _preLatchStates.Remove(root);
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
        if (WindowPlacement.TryGetCenter(hwnd, out var cx, out var cy))
        {
            fromIndex = ZoneNavigation.IndexContainingPoint(leaves, cx, cy);
        }
        else
        {
            fromIndex = -1;
        }

        if (fromIndex < 0)
        {
            fromIndex = 0;
        }

        var toIndex = ZoneNavigation.FindNeighborIndex(leaves, fromIndex, direction);
        if (toIndex < 0)
        {
            return false;
        }

        return TrySnapOrForceToZoneIndex(hwnd, toIndex, borderless, monitor);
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
        if (!resistant && Place(hwnd, target))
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
        if (!resistant && TrySnapWindowToZoneIndex(hwnd, zoneIndex, monitorOverride))
        {
            return true;
        }

        if (borderless.TryForceWindow(hwnd, forceDuration, zoneIndex, monitorOverride))
        {
            return true;
        }

        if (createdPreLatch)
        {
            ClearPreLatchState(hwnd);
        }

        return false;
    }

    public bool TrySnapMaximizedWindow(IntPtr hwnd)
    {
        if (!config.General.SnapOnMaximize)
        {
            return false;
        }

        // Hold Shift while clicking Maximize to do a normal full-monitor maximize.
        if (NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT))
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

    public bool Place(IntPtr hwnd, RegionRect visibleTarget, bool animate = true, bool recordPreLatch = true)
    {
        if (hwnd == IntPtr.Zero || visibleTarget.Width <= 0 || visibleTarget.Height <= 0)
        {
            return false;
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
        if (!animate
            && WindowPlacement.TryGetVisibleBounds(hwnd, out var visible)
            && !WindowPlacement.RectApproximatelyEquals(visible, visibleTarget, tolerance: 8))
        {
            if (createdPreLatch)
            {
                ClearPreLatchState(hwnd);
            }

            return false;
        }

        return true;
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

    private sealed class PreLatchState
    {
        public required IntPtr Hwnd { get; init; }

        public required RegionRect OriginalVisibleBounds { get; init; }

        public required uint OriginalDpi { get; init; }

        public bool HasSavedStyles { get; set; }

        public int OriginalStyle { get; set; }

        public int OriginalExStyle { get; set; }
    }
}
