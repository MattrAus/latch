using System.Runtime.InteropServices;
using System.Windows.Threading;
using Latch.App.Native;
using Latch.App.Overlay;
using Latch.Core.Layout;

namespace Latch.App.Services;

/// <summary>
/// Latch maximize zone picker (Win11 Snap Layouts–style, out-of-process).
/// Polls cursor position (no mouse hook / DLL injection) and shows zone cells when the
/// pointer dwells on a window's maximize button. Native Windows snap layouts are suppressed
/// while this feature is enabled via <see cref="WindowsSnapLayoutsPolicy"/>.
/// </summary>
public sealed class CaptionSnapFlyoutService : IDisposable
{
    private static readonly TimeSpan HoverDwell = TimeSpan.FromMilliseconds(380);
    private static readonly TimeSpan LeaveGrace = TimeSpan.FromMilliseconds(220);
    private static readonly TimeSpan IdlePollInterval = TimeSpan.FromMilliseconds(125);
    private static readonly TimeSpan ActivePollInterval = TimeSpan.FromMilliseconds(33);

    private readonly LayoutSession _layouts;
    private readonly MonitorService _monitors;
    private readonly WindowSnapper _snapper;
    private readonly BorderlessForceService _borderless;
    private readonly ConfigService _config;
    private readonly DispatcherTimer _pollTimer;
    private readonly SnapFlyoutWindow _flyout;

    private IntPtr _hoverHwnd;
    private NativeMethods.Rect _maximizeRect;
    private NativeMethods.POINT _lastIdlePt = new() { X = int.MinValue, Y = int.MinValue };
    private DateTime _hoverSinceUtc;
    private DateTime _leftUiSinceUtc;
    private bool _flyoutOpen;
    private bool _pointerOverFlyout;

    public CaptionSnapFlyoutService(
        LayoutSession layouts,
        MonitorService monitors,
        WindowSnapper snapper,
        BorderlessForceService borderless,
        ConfigService config,
        WindowsThemeService theme)
    {
        _layouts = layouts;
        _monitors = monitors;
        _snapper = snapper;
        _borderless = borderless;
        _config = config;

        _flyout = new SnapFlyoutWindow(theme);
        _flyout.ZoneChosen += OnZoneChosen;
        _flyout.PointerLeft += () =>
        {
            _pointerOverFlyout = false;
            _leftUiSinceUtc = DateTime.UtcNow;
        };

        _pollTimer = new DispatcherTimer { Interval = IdlePollInterval };
        _pollTimer.Tick += OnPollTick;
        _pollTimer.Start();
    }

    public event Action<string>? StatusChanged;

    public void Handle(WindowLifecycleEvent evt)
    {
        if (_hoverHwnd == IntPtr.Zero)
        {
            return;
        }

        if (evt.Hwnd != _hoverHwnd)
        {
            return;
        }

        switch (evt.Kind)
        {
            case WindowLifecycleKind.Destroyed:
            case WindowLifecycleKind.Hidden:
            case WindowLifecycleKind.MoveSizeStart:
                Dismiss();
                break;
        }
    }

    private void OnPollTick(object? sender, EventArgs e)
    {
        if (!_config.General.CaptionSnapFlyout)
        {
            if (_flyoutOpen || _hoverHwnd != IntPtr.Zero)
            {
                Dismiss();
            }

            SetTimerInterval(TimeSpan.FromMilliseconds(1000));
            return;
        }

        if (!NativeMethods.GetCursorPos(out var pt))
        {
            return;
        }

        if (NativeMethods.IsKeyDown(NativeMethods.VK_ESCAPE) && _flyoutOpen)
        {
            Dismiss();
            return;
        }

        // Ignore while primary button is held (drag / click-maximize in progress).
        if (NativeMethods.IsKeyDown(NativeMethods.VK_LBUTTON) && !_flyoutOpen)
        {
            ResetHoverTracking();
            return;
        }

        if (_flyoutOpen)
        {
            SetTimerInterval(ActivePollInterval);
            UpdateOpenFlyout(pt.X, pt.Y);
            return;
        }

        // Skip WindowFromPoint & DWM queries when idle and the cursor hasn't moved at all.
        if (_hoverHwnd == IntPtr.Zero && pt.X == _lastIdlePt.X && pt.Y == _lastIdlePt.Y)
        {
            return;
        }

        _lastIdlePt = pt;
        TrackHoverTowardFlyout(pt.X, pt.Y);
        SetTimerInterval(_hoverHwnd != IntPtr.Zero ? ActivePollInterval : IdlePollInterval);
    }

    private void SetTimerInterval(TimeSpan target)
    {
        if (_pollTimer.Interval != target)
        {
            _pollTimer.Interval = target;
        }
    }

    private void TrackHoverTowardFlyout(int x, int y)
    {
        var under = NativeMethods.WindowFromPoint(new NativeMethods.POINT { X = x, Y = y });
        var root = WindowPlacement.GetRoot(under);
        if (!WindowSnapper.IsSnappable(root) || !IsNearCaptionButtons(root, x, y) || !IsPointerOverMaximize(root, x, y))
        {
            ResetHoverTracking();
            return;
        }

        // Geometry is best-effort for leave tracking; hit-test already confirmed the button.
        if (!TryGetMaximizeRect(root, out var maxRect))
        {
            maxRect = SyntheticMaximizeRect(x, y);
        }

        if (_hoverHwnd != root)
        {
            _hoverHwnd = root;
            _maximizeRect = maxRect;
            _hoverSinceUtc = DateTime.UtcNow;
            return;
        }

        // Refresh bounds while dwelling — window may have moved.
        _maximizeRect = maxRect;
        if (DateTime.UtcNow - _hoverSinceUtc < HoverDwell)
        {
            return;
        }

        OpenFlyout(root, maxRect);
    }

    private void UpdateOpenFlyout(int x, int y)
    {
        _pointerOverFlyout = _flyout.ContainsScreenPoint(x, y);
        var overMaximize = _hoverHwnd != IntPtr.Zero
                           && (CaptionButtonBounds.ContainsPoint(_maximizeRect, x, y)
                               || IsPointerOverMaximize(_hoverHwnd, x, y));

        if (_pointerOverFlyout || overMaximize)
        {
            _leftUiSinceUtc = default;
            // Keep maximize rect fresh while still hovering the button.
            if (overMaximize
                && TryGetMaximizeRect(_hoverHwnd, out var refreshed))
            {
                _maximizeRect = refreshed;
            }

            return;
        }

        if (_leftUiSinceUtc == default)
        {
            _leftUiSinceUtc = DateTime.UtcNow;
            return;
        }

        if (DateTime.UtcNow - _leftUiSinceUtc >= LeaveGrace)
        {
            Dismiss();
        }
    }

    private void OpenFlyout(IntPtr hwnd, NativeMethods.Rect maximizeRect)
    {
        var monitor = _monitors.FromWindow(hwnd) ?? _monitors.FromCursor();
        if (monitor is null)
        {
            return;
        }

        var layout = _layouts.GetActive(monitor.Key, monitor.WorkArea);
        _maximizeRect = maximizeRect;
        _hoverHwnd = hwnd;
        _flyoutOpen = true;
        _leftUiSinceUtc = default;
        _pointerOverFlyout = false;

        _flyout.ShowForLayout(
            layout,
            monitor.WorkArea,
            maximizeRect.Right,
            maximizeRect.Bottom,
            layout.Name,
            animate: _config.General.AnimateWindowSnap && NativeMethods.AreClientAreaAnimationsEnabled());
    }

    private void OnZoneChosen(int zoneIndex)
    {
        var hwnd = _hoverHwnd;
        var monitor = hwnd != IntPtr.Zero ? _monitors.FromWindow(hwnd) : null;
        Dismiss();

        if (hwnd == IntPtr.Zero || !WindowSnapper.IsSnappable(hwnd))
        {
            StatusChanged?.Invoke("Window is no longer available.");
            return;
        }

        if (_snapper.TrySnapOrForceToZoneIndex(hwnd, zoneIndex, _borderless, monitor))
        {
            var title = WindowSnapper.TryGetTitle(hwnd);
            StatusChanged?.Invoke(
                string.IsNullOrWhiteSpace(title)
                    ? $"Latched window into Zone {zoneIndex + 1}."
                    : $"Latched “{title}” into Zone {zoneIndex + 1}.");
        }
        else
        {
            StatusChanged?.Invoke("Could not snap that window into the selected zone.");
        }
    }

    private static bool IsNearCaptionButtons(IntPtr root, int x, int y)
    {
        if (!NativeMethods.GetWindowRect(root, out var rect))
        {
            return false;
        }

        var dpi = NativeMethods.GetDpiForWindow(root);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var bandHeight = Math.Max(40, (int)Math.Round(48 * scale));
        var bandWidth = Math.Max(140, (int)Math.Round(180 * scale));
        return y >= rect.Top
               && y < rect.Top + bandHeight
               && x >= rect.Right - bandWidth
               && x < rect.Right;
    }

    private static bool IsPointerOverMaximize(IntPtr root, int x, int y)
    {
        if (WindowSnapper.IsLatchMainWindow(root))
        {
            return TryGetLatchMaximizeButton(root, out var latchRect)
                   && CaptionButtonBounds.ContainsPoint(latchRect, x, y);
        }

        return CaptionButtonBounds.IsPointerOverMaximizeButton(root, x, y);
    }

    private static bool TryGetMaximizeRect(IntPtr root, out NativeMethods.Rect maxRect)
    {
        if (WindowSnapper.IsLatchMainWindow(root))
        {
            return TryGetLatchMaximizeButton(root, out maxRect);
        }

        return CaptionButtonBounds.TryGetMaximizeButtonScreenRect(root, out maxRect);
    }

    private static NativeMethods.Rect SyntheticMaximizeRect(int x, int y) =>
        new()
        {
            Left = x - 12,
            Top = y - 12,
            Right = x + 12,
            Bottom = y + 12,
        };

    /// <summary>
    /// Latch draws its own caption buttons (44px each: minimize, maximize, close) in the web title bar.
    /// DWM caption bounds do not line up with that strip.
    /// </summary>
    private static bool TryGetLatchMaximizeButton(IntPtr hwnd, out NativeMethods.Rect screenRect)
    {
        screenRect = default;
        if (!WindowPlacement.TryGetVisibleBounds(hwnd, out var visibleBounds))
        {
            return false;
        }

        var dpi = NativeMethods.GetDpiForWindow(hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;

        var button = Math.Max(1, (int)Math.Round(44 * scale));
        var right = (int)Math.Round(visibleBounds.X + visibleBounds.Width);
        var top = (int)Math.Round(visibleBounds.Y);
        if (NativeMethods.IsZoomed(hwnd))
        {
            var hMon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            var info = new NativeMethods.MonitorInfoEx
            {
                cbSize = Marshal.SizeOf<NativeMethods.MonitorInfoEx>(),
            };
            if (hMon != IntPtr.Zero && NativeMethods.GetMonitorInfo(hMon, ref info))
            {
                right = info.rcWork.Right;
                top = info.rcWork.Top;
            }
        }

        screenRect = new NativeMethods.Rect
        {
            Left = right - (button * 2),
            Top = top,
            Right = right - button,
            Bottom = top + button,
        };
        return screenRect.Width > 0 && screenRect.Height > 0;
    }

    private void ResetHoverTracking()
    {
        _hoverHwnd = IntPtr.Zero;
        _maximizeRect = default;
        _hoverSinceUtc = default;
    }

    private void Dismiss()
    {
        ResetHoverTracking();
        _flyoutOpen = false;
        _pointerOverFlyout = false;
        _leftUiSinceUtc = default;
        SetTimerInterval(IdlePollInterval);
        _flyout.HideFlyout();
    }

    public void DismissForDisplayChange() => Dismiss();

    public void Dispose()
    {
        _pollTimer.Stop();
        _pollTimer.Tick -= OnPollTick;
        _flyout.ZoneChosen -= OnZoneChosen;
        Dismiss();
        _flyout.Close();
    }
}
