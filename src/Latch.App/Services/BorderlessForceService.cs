using System.Runtime.InteropServices;
using System.Windows.Threading;
using Latch.App.Native;
using Latch.Core.Layout;
using Latch.Core.Regions;

namespace Latch.App.Services;

/// <summary>
/// Out-of-process force of borderless windowed placement into a region.
/// Uses event-driven SetWinEventHook (WINEVENT_OUTOFCONTEXT scoped to the pinned PID — zero polling while
/// the game stays in its zone, zero DLL injection) with a 2.5s housekeeping timer for timed pins.
/// </summary>
public sealed class BorderlessForceService : IDisposable
{
    public static readonly TimeSpan DefaultReassertDuration = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan HousekeepingInterval = TimeSpan.FromMilliseconds(2500);
    private static readonly TimeSpan MinEnforceSpacing = TimeSpan.FromMilliseconds(50);

    private readonly LayoutSession _layouts;
    private readonly MonitorService _monitors;
    private readonly WindowSnapAnimator? _snapAnimator;
    private readonly WindowSnapper? _snapper;
    private readonly DispatcherTimer _housekeepingTimer;
    private readonly NativeMethods.WinEventProc _winEventProc;
    private readonly Dictionary<IntPtr, PinState> _pins = [];
    private readonly Dictionary<uint, List<IntPtr>> _pidHooks = [];
    private IntPtr _lastPinnedHwnd;
    private bool _disposed;

    public BorderlessForceService(
        LayoutSession layouts,
        MonitorService monitors,
        WindowSnapAnimator? snapAnimator = null,
        WindowSnapper? snapper = null)
    {
        _layouts = layouts;
        _monitors = monitors;
        _snapAnimator = snapAnimator;
        _snapper = snapper;
        // Root delegate on field so GC never collects the unmanaged callback.
        _winEventProc = OnPinnedProcessWinEvent;
        _housekeepingTimer = new DispatcherTimer { Interval = HousekeepingInterval };
        _housekeepingTimer.Tick += OnHousekeepingTick;
    }

    public event Action<string>? StatusChanged;

    public bool IsPinned => _pins.Count > 0;

    public IntPtr? PinnedHwnd =>
        _lastPinnedHwnd != IntPtr.Zero && _pins.ContainsKey(_lastPinnedHwnd)
            ? _lastPinnedHwnd
            : _pins.Keys.FirstOrDefault() is var first && first != IntPtr.Zero
                ? first
                : null;

    public bool IsWindowPinned(IntPtr hwnd) =>
        hwnd != IntPtr.Zero && _pins.ContainsKey(WindowPlacement.GetRoot(hwnd));

    public bool TryForceForeground(TimeSpan? duration = null, IntPtr fallbackExternalHwnd = default)
    {
        var fg = NativeMethods.GetForegroundWindow();
        var target = WindowSnapper.IsSnappable(fg) && !WindowSnapper.IsLatchMainWindow(fg)
            ? fg
            : fallbackExternalHwnd;
        // Hotkey / tray force matches launch-rule Borderless: pin while the window stays open.
        return TryForceWindow(target, duration ?? Timeout.InfiniteTimeSpan);
    }

    public bool TryForceToRect(IntPtr hwnd, RegionRect target, TimeSpan? duration = null)
    {
        hwnd = WindowPlacement.GetRoot(hwnd);
        if (WindowSnapper.IsLatchMainWindow(hwnd))
        {
            StatusChanged?.Invoke("Borderless force stays off for Latch's own window.");
            return false;
        }

        if (!WindowSnapper.IsSnappable(hwnd))
        {
            StatusChanged?.Invoke("Pick or focus an app window first.");
            return false;
        }

        if (target.Width <= 0 || target.Height <= 0)
        {
            return false;
        }

        return BeginForce(hwnd, target, duration);
    }

    public bool TryForceWindow(
        IntPtr hwnd,
        TimeSpan? duration = null,
        int? zoneIndex = null,
        MonitorInfoDto? monitorOverride = null)
    {
        hwnd = WindowPlacement.GetRoot(hwnd);
        if (WindowSnapper.IsLatchMainWindow(hwnd))
        {
            StatusChanged?.Invoke("Borderless force stays off for Latch's own window.");
            return false;
        }

        if (!WindowSnapper.IsSnappable(hwnd))
        {
            StatusChanged?.Invoke("Pick or focus an app window first.");
            return false;
        }

        if (Elevation.LooksInaccessible(hwnd) && !Elevation.IsCurrentProcessElevated())
        {
            StatusChanged?.Invoke(
                "Target looks elevated/inaccessible. Run Latch as Administrator to control elevated games.");
        }

        if (!TryResolveTarget(hwnd, zoneIndex, monitorOverride, out var target))
        {
            StatusChanged?.Invoke("Could not resolve a target zone.");
            return false;
        }

        return BeginForce(hwnd, target, duration);
    }

    public void UpdatePinnedTargetIfTracked(IntPtr hwnd, RegionRect newTarget)
    {
        hwnd = WindowPlacement.GetRoot(hwnd);
        if (_pins.TryGetValue(hwnd, out var existing))
        {
            existing.Target = newTarget;
        }
    }

    private bool BeginForce(IntPtr hwnd, RegionRect target, TimeSpan? duration)
    {
        if (_disposed)
        {
            return false;
        }

        _snapper?.RememberPlacementForUndo(hwnd);

        if (LooksLikeExclusiveFullscreen(hwnd))
        {
            StatusChanged?.Invoke(
                "Looks like exclusive fullscreen — set Borderless Windowed in the game, then retry. Still attempting force.");
        }

        // Preserve infinite "Pin while open" when moving an already-pinned window across zones.
        if (duration is null && _pins.TryGetValue(hwnd, out var existing) && existing.Until is null)
        {
            duration = Timeout.InfiniteTimeSpan;
        }

        duration ??= DefaultReassertDuration;
        _snapAnimator?.Cancel(hwnd);

        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        DateTime? until = duration == Timeout.InfiniteTimeSpan
            ? null
            : DateTime.UtcNow + duration.Value;

        var createdPreLatch = _snapper?.RecordOriginalStylesBeforeBorderless(hwnd) == true;
        var pin = new PinState(hwnd, pid, target, until);
        if (!ApplyOnce(pin, forceStyles: true))
        {
            RemovePinInternal(hwnd);
            if (createdPreLatch)
            {
                _snapper?.ClearPreLatchState(hwnd);
            }

            StatusChanged?.Invoke("Failed to place window (elevation / UIPI?). Run Latch elevated if the game is elevated.");
            return false;
        }

        _snapper?.ApplyLatchedSquareCorners(hwnd);

        pin.LastEnforcedUtc = DateTime.UtcNow;
        _pins[hwnd] = pin;
        _lastPinnedHwnd = hwnd;
        EnsureProcessHooked(pid);

        if (!_housekeepingTimer.IsEnabled)
        {
            _housekeepingTimer.Start();
        }

        var title = WindowSnapper.TryGetTitle(hwnd);
        var label = string.IsNullOrWhiteSpace(title) ? "window" : $"“{title}”";
        StatusChanged?.Invoke(
            pin.Until is null
                ? $"Forced borderless + pinned {label} while open (Alt+Win+U to unlatch)."
                : $"Forced borderless on {label}; holding for {(int)duration.Value.TotalSeconds}s (Alt+Win+U to unlatch).");
        return true;
    }

    public bool RemovePin(IntPtr hwnd) =>
        hwnd != IntPtr.Zero && RemovePinInternal(WindowPlacement.GetRoot(hwnd));

    public bool UnpinAndRestoreAll(string? status = null)
    {
        var pinnedRoots = _pins.Keys.ToList();
        ClearPin(status: null);

        var anyRestored = pinnedRoots.Count > 0;
        if (_snapper is not null)
        {
            foreach (var root in pinnedRoots)
            {
                if (NativeMethods.IsWindow(root))
                {
                    anyRestored |= _snapper.TryUnlatchWindow(root, borderless: null, allowFallbackRestore: false);
                }
                else
                {
                    _snapper.NotifyWindowDestroyed(root);
                }
            }
        }

        if (status is not null)
        {
            StatusChanged?.Invoke(status);
        }

        return anyRestored;
    }

    public bool TogglePinForeground(IntPtr fallbackExternalHwnd = default)
    {
        var fg = NativeMethods.GetForegroundWindow();
        var candidate = WindowSnapper.IsSnappable(fg) && !WindowSnapper.IsLatchMainWindow(fg)
            ? WindowPlacement.GetRoot(fg)
            : WindowPlacement.GetRoot(fallbackExternalHwnd);

        if (candidate != IntPtr.Zero && _pins.ContainsKey(candidate))
        {
            var title = WindowSnapper.TryGetTitle(candidate);
            RemovePinInternal(candidate);
            _snapper?.TryUnlatchWindow(candidate, borderless: null, allowFallbackRestore: false);
            StatusChanged?.Invoke(
                string.IsNullOrWhiteSpace(title)
                    ? "Unlatched window."
                    : $"Unlatched “{title}”.");
            return true;
        }

        if (candidate == IntPtr.Zero && _pins.Count > 0)
        {
            UnpinAndRestoreAll("Stopped forcing and unlatched window.");
            return true;
        }

        return TryForceForeground(Timeout.InfiniteTimeSpan, fallbackExternalHwnd);
    }

    public void ClearPin(string? status = null)
    {
        foreach (var pin in _pins.Values)
        {
            pin.TrailingTimer?.Stop();
        }

        _pins.Clear();
        _lastPinnedHwnd = IntPtr.Zero;
        UnhookAllProcesses();
        _housekeepingTimer.Stop();

        if (status is not null)
        {
            StatusChanged?.Invoke(status);
        }
    }

    public void NotifyWindowDestroyed(IntPtr hwnd)
    {
        var root = WindowPlacement.GetRoot(hwnd);
        _snapper?.NotifyWindowDestroyed(root);
        if (RemovePinInternal(root))
        {
            StatusChanged?.Invoke("Pinned window closed.");
        }
    }

    private void EnsureProcessHooked(uint pid)
    {
        if (pid == 0 || _pidHooks.ContainsKey(pid))
        {
            return;
        }

        var flags = NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS;
        var hooks = new List<IntPtr>(2);

        // 1. Window position / size / bounds change for this PID only
        var locHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
            NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero,
            _winEventProc,
            pid,
            0,
            flags);
        if (locHook != IntPtr.Zero)
        {
            hooks.Add(locHook);
        }

        // 2. Restore from minimize / maximize / style state transitions for this PID only
        var stateHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_OBJECT_STATECHANGE,
            NativeMethods.EVENT_OBJECT_STATECHANGE,
            IntPtr.Zero,
            _winEventProc,
            pid,
            0,
            flags);
        if (stateHook != IntPtr.Zero)
        {
            hooks.Add(stateHook);
        }

        var minEndHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_MINIMIZEEND,
            NativeMethods.EVENT_SYSTEM_MINIMIZEEND,
            IntPtr.Zero,
            _winEventProc,
            pid,
            0,
            flags);
        if (minEndHook != IntPtr.Zero)
        {
            hooks.Add(minEndHook);
        }

        if (hooks.Count > 0)
        {
            _pidHooks[pid] = hooks;
        }
    }

    private void PruneUnusedProcessHooks()
    {
        if (_pidHooks.Count == 0)
        {
            return;
        }

        var activePids = _pins.Values.Select(p => p.ProcessId).ToHashSet();
        foreach (var pid in _pidHooks.Keys.Where(pid => !activePids.Contains(pid)).ToList())
        {
            if (_pidHooks.Remove(pid, out var hooks))
            {
                foreach (var h in hooks)
                {
                    NativeMethods.UnhookWinEvent(h);
                }
            }
        }
    }

    private void UnhookAllProcesses()
    {
        foreach (var hooks in _pidHooks.Values)
        {
            foreach (var h in hooks)
            {
                NativeMethods.UnhookWinEvent(h);
            }
        }

        _pidHooks.Clear();
    }

    private bool RemovePinInternal(IntPtr root)
    {
        if (!_pins.Remove(root, out var removed))
        {
            return false;
        }

        removed.TrailingTimer?.Stop();
        if (_lastPinnedHwnd == root)
        {
            _lastPinnedHwnd = IntPtr.Zero;
        }

        PruneUnusedProcessHooks();
        if (_pins.Count == 0 && _housekeepingTimer.IsEnabled)
        {
            _housekeepingTimer.Stop();
        }

        return true;
    }

    private void OnPinnedProcessWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed
            || hwnd == IntPtr.Zero
            || idObject != NativeMethods.OBJID_WINDOW
            || idChild != NativeMethods.CHILDID_SELF)
        {
            return;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        if (!_pins.TryGetValue(root, out var pin))
        {
            return;
        }

        EnforcePinWithRateLimit(pin);
    }

    private void EnforcePinWithRateLimit(PinState pin)
    {
        if (!NativeMethods.IsWindow(pin.Hwnd))
        {
            RemovePinInternal(pin.Hwnd);
            StatusChanged?.Invoke("Pinned window closed.");
            return;
        }

        var now = DateTime.UtcNow;
        if (pin.Until is { } until && now >= until)
        {
            ApplyOnce(pin, forceStyles: false);
            RemovePinInternal(pin.Hwnd);
            StatusChanged?.Invoke("Re-assert finished.");
            return;
        }

        // Don't fight the user while they are actively Shift+Dragging the window to another zone.
        if (NativeMethods.IsKeyDown(NativeMethods.VK_LBUTTON)
            && NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT))
        {
            return;
        }

        // Fast-path: if already at target bounds and borderless, return immediately (0 SetWindowPos calls).
        if (NativeMethods.IsIconic(pin.Hwnd)
            || (WindowPlacement.TryGetVisibleBounds(pin.Hwnd, out var visible)
                && WindowPlacement.RectApproximatelyEquals(visible, pin.Target)
                && !NeedsBorderlessStyleFix(pin.Hwnd)))
        {
            return;
        }

        // Rate-limit actual SetWindowPos calls to prevent feedback loops if a game fights inside WM_SIZE.
        var elapsed = now - pin.LastEnforcedUtc;
        if (elapsed < MinEnforceSpacing)
        {
            ScheduleTrailingEnforce(pin, MinEnforceSpacing - elapsed);
            return;
        }

        pin.LastEnforcedUtc = now;
        if (!ApplyOnce(pin, forceStyles: false))
        {
            pin.ConsecutiveFailures++;
            if (pin.ConsecutiveFailures >= 8)
            {
                RemovePinInternal(pin.Hwnd);
                StatusChanged?.Invoke("Stopped re-assert after repeated SetWindowPos failures (permission?).");
            }
        }
        else
        {
            pin.ConsecutiveFailures = 0;
            _snapper?.ApplyLatchedSquareCorners(pin.Hwnd);
        }
    }

    private void ScheduleTrailingEnforce(PinState pin, TimeSpan delay)
    {
        if (pin.TrailingTimer is { IsEnabled: true })
        {
            return;
        }

        pin.TrailingTimer ??= new DispatcherTimer();
        pin.TrailingTimer.Interval = delay < TimeSpan.FromMilliseconds(16)
            ? TimeSpan.FromMilliseconds(16)
            : delay;
        pin.TrailingTimer.Tick -= pin.OnTrailingTick;
        pin.OnTrailingTick = (_, _) =>
        {
            pin.TrailingTimer?.Stop();
            if (_pins.ContainsKey(pin.Hwnd))
            {
                EnforcePinWithRateLimit(pin);
            }
        };
        pin.TrailingTimer.Tick += pin.OnTrailingTick;
        pin.TrailingTimer.Start();
    }

    private void OnHousekeepingTick(object? sender, EventArgs e)
    {
        if (_pins.Count == 0)
        {
            _housekeepingTimer.Stop();
            UnhookAllProcesses();
            return;
        }

        foreach (var pin in _pins.Values.ToList())
        {
            EnforcePinWithRateLimit(pin);
        }
    }

    private bool TryResolveTarget(
        IntPtr hwnd,
        int? zoneIndex,
        MonitorInfoDto? monitorOverride,
        out RegionRect target)
    {
        target = default;
        var monitor = monitorOverride ?? _monitors.FromWindow(hwnd) ?? _monitors.FromCursor();
        if (monitor is null)
        {
            return false;
        }

        // Games: use full monitor bounds so taskbar doesn't inset the region.
        var area = monitor.Bounds;
        var layout = _layouts.GetActive(monitor.Key, area);
        var leaves = RegionGeometry.Flatten(layout, area);
        if (leaves.Count == 0)
        {
            return false;
        }

        if (zoneIndex is { } idx && idx >= 0)
        {
            target = leaves[Math.Clamp(idx, 0, leaves.Count - 1)];
            return target.Width > 0 && target.Height > 0;
        }

        var fg = NativeMethods.GetForegroundWindow();
        int hx;
        int hy;
        if (fg == hwnd && NativeMethods.GetCursorPos(out var pt))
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

        var leaf = RegionGeometry.HitTest(layout, area, hx, hy) ?? leaves[0];
        if (leaf.Width <= 0 || leaf.Height <= 0)
        {
            return false;
        }

        target = leaf;
        return true;
    }

    private static bool ApplyOnce(PinState pin, bool forceStyles)
    {
        if (!forceStyles)
        {
            if (NativeMethods.IsIconic(pin.Hwnd))
            {
                return true;
            }

            if (WindowPlacement.TryGetVisibleBounds(pin.Hwnd, out var visible)
                && WindowPlacement.RectApproximatelyEquals(visible, pin.Target)
                && !NeedsBorderlessStyleFix(pin.Hwnd))
            {
                return true;
            }
        }

        if (forceStyles || NeedsBorderlessStyleFix(pin.Hwnd))
        {
            ForceBorderlessStyles(pin.Hwnd);
        }

        return PlaceExact(pin.Hwnd, pin.Target);
    }

    private static bool NeedsBorderlessStyleFix(IntPtr hwnd)
    {
        if (NativeMethods.IsZoomed(hwnd))
        {
            return true;
        }

        var style = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_STYLE);
        if ((style & (NativeMethods.WS_CAPTION | NativeMethods.WS_THICKFRAME | NativeMethods.WS_MAXIMIZE)) != 0)
        {
            return true;
        }

        var ex = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_EXSTYLE);
        return (ex & NativeMethods.WS_EX_TOPMOST) != 0;
    }

    public static void ForceBorderlessStyles(IntPtr hwnd)
    {
        if (NativeMethods.IsZoomed(hwnd) || NativeMethods.IsIconic(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        }

        var style = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_STYLE);
        style &= ~(NativeMethods.WS_MAXIMIZE | NativeMethods.WS_MINIMIZE | NativeMethods.WS_CAPTION
                   | NativeMethods.WS_BORDER | NativeMethods.WS_DLGFRAME | NativeMethods.WS_SYSMENU
                   | NativeMethods.WS_THICKFRAME);
        style |= NativeMethods.WS_POPUP | NativeMethods.WS_VISIBLE | NativeMethods.WS_CLIPSIBLINGS
                 | NativeMethods.WS_CLIPCHILDREN;
        NativeMethods.SetWindowStyle(hwnd, NativeMethods.GWL_STYLE, style);

        var ex = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_EXSTYLE);
        ex &= ~(NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_DLGMODALFRAME | NativeMethods.WS_EX_TOOLWINDOW);
        ex |= NativeMethods.WS_EX_APPWINDOW;
        NativeMethods.SetWindowStyle(hwnd, NativeMethods.GWL_EXSTYLE, ex);

        NativeMethods.SetWindowPos(
            hwnd,
            (IntPtr)NativeMethods.HWND_NOTOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE
            | NativeMethods.SWP_FRAMECHANGED);
    }

    public static bool PlaceExact(IntPtr hwnd, RegionRect visibleTarget)
    {
        if (!WindowPlacement.TryGetOuterRectForVisibleBounds(hwnd, visibleTarget, out var outer))
        {
            outer = visibleTarget;
        }

        return NativeMethods.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            (int)Math.Round(outer.X),
            (int)Math.Round(outer.Y),
            (int)Math.Round(outer.Width),
            (int)Math.Round(outer.Height),
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
    }

    public static bool LooksLikeExclusiveFullscreen(IntPtr hwnd)
    {
        if (!WindowPlacement.TryGetVisibleBounds(hwnd, out var visible))
        {
            return false;
        }

        var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MonitorInfoEx
        {
            cbSize = Marshal.SizeOf<NativeMethods.MonitorInfoEx>(),
            szDevice = string.Empty,
        };
        if (!NativeMethods.GetMonitorInfo(monitor, ref info))
        {
            return false;
        }

        var covers =
            Math.Abs(visible.X - info.rcMonitor.Left) <= 2
            && Math.Abs(visible.Y - info.rcMonitor.Top) <= 2
            && Math.Abs(visible.Width - info.rcMonitor.Width) <= 4
            && Math.Abs(visible.Height - info.rcMonitor.Height) <= 4;

        if (!covers)
        {
            return false;
        }

        var style = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_STYLE);
        return (style & NativeMethods.WS_CAPTION) == 0;
    }

    public static bool LooksSoftResistant(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd) || WindowSnapper.IsLatchMainWindow(hwnd))
        {
            return false;
        }

        if (LooksLikeExclusiveFullscreen(hwnd))
        {
            return true;
        }

        var style = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_STYLE);
        var hasChrome = (style & NativeMethods.WS_CAPTION) != 0
                        || (style & NativeMethods.WS_THICKFRAME) != 0;
        if (!hasChrome)
        {
            return true;
        }

        var exe = ProcessPathResolver.TryGetExeName(hwnd);
        return exe is not null
               && exe.Contains("Shipping", StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        _disposed = true;
        ClearPin();
        _housekeepingTimer.Tick -= OnHousekeepingTick;
    }

    private sealed class PinState(IntPtr hwnd, uint processId, RegionRect target, DateTime? until)
    {
        public IntPtr Hwnd { get; } = hwnd;
        public uint ProcessId { get; } = processId;
        public RegionRect Target { get; set; } = target;
        public DateTime? Until { get; } = until;
        public DateTime LastEnforcedUtc { get; set; }
        public int ConsecutiveFailures { get; set; }
        public DispatcherTimer? TrailingTimer { get; set; }
        public EventHandler? OnTrailingTick { get; set; }
    }
}
