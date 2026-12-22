using System.Runtime.InteropServices;

namespace Latch.App.Native;

/// <summary>
/// Detects the maximize / restore caption-button hit target for out-of-process hover detection.
/// Limitations vs real Win11 Snap Layouts:
/// - Custom / client-drawn title bars (Electron, Chromium, WinUI, Office) may not return HTMAXBUTTON
///   from WM_NCHITTEST; we fall back to DWM caption bounds / a top-right frame estimate.
/// - Latch never hooks ShellExperienceHost; <see cref="WindowsSnapLayoutsPolicy"/> turns off the
///   native maximize snap-layouts flyout while Latch's picker is enabled so the two do not stack.
/// - Only classic WS_MAXIMIZEBOX windows are targeted; windows without a maximize button are skipped.
/// </summary>
internal static class CaptionButtonBounds
{
    private const int DwmOk = 0;
    private const uint HitTestTimeoutMs = 80;

    /// <summary>
    /// True when the screen point is over the maximize / restore affordance for <paramref name="hwnd"/>.
    /// Prefers a live <c>WM_NCHITTEST</c> (accurate for standard frames); falls back to geometry.
    /// </summary>
    public static bool IsPointerOverMaximizeButton(IntPtr hwnd, int screenX, int screenY)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        var style = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_STYLE);
        if ((style & NativeMethods.WS_MAXIMIZEBOX) == 0)
        {
            return false;
        }

        if (TryHitTestMaximize(hwnd, screenX, screenY))
        {
            return true;
        }

        return TryGetMaximizeButtonScreenRect(hwnd, out var rect)
               && ContainsPoint(rect, screenX, screenY);
    }

    /// <summary>
    /// Returns screen-space bounds for the maximize / restore button when available
    /// (used for leave-grace tracking after the flyout opens).
    /// </summary>
    public static bool TryGetMaximizeButtonScreenRect(IntPtr hwnd, out NativeMethods.Rect screenRect)
    {
        screenRect = default;
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        var style = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_STYLE);
        if ((style & NativeMethods.WS_MAXIMIZEBOX) == 0)
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(hwnd, out var windowRect))
        {
            return false;
        }

        if (TryFromDwm(hwnd, windowRect, out screenRect))
        {
            return screenRect.Width > 0 && screenRect.Height > 0;
        }

        return TryFromEstimate(hwnd, windowRect, out screenRect);
    }

    public static bool ContainsPoint(in NativeMethods.Rect rect, int x, int y) =>
        x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom;

    private static bool TryHitTestMaximize(IntPtr hwnd, int screenX, int screenY)
    {
        // WM_NCHITTEST expects absolute screen coordinates in lParam.
        var lParam = NativeMethods.MakeScreenLParam(screenX, screenY);
        var sent = NativeMethods.SendMessageTimeout(
            hwnd,
            NativeMethods.WM_NCHITTEST,
            IntPtr.Zero,
            lParam,
            NativeMethods.SMTO_ABORTIFHUNG | NativeMethods.SMTO_NORMAL,
            HitTestTimeoutMs,
            out var result);
        if (sent == IntPtr.Zero)
        {
            return false;
        }

        return result.ToInt32() == NativeMethods.HTMAXBUTTON;
    }

    private static bool TryFromDwm(IntPtr hwnd, in NativeMethods.Rect windowRect, out NativeMethods.Rect screenRect)
    {
        screenRect = default;
        var hr = NativeMethods.DwmGetWindowAttribute(
            hwnd,
            NativeMethods.DWMWA_CAPTION_BUTTON_BOUNDS,
            out NativeMethods.Rect relative,
            Marshal.SizeOf<NativeMethods.Rect>());
        if (hr != DwmOk || relative.Width <= 0 || relative.Height <= 0)
        {
            return false;
        }

        // DWM returns window-relative coords covering the min/max/close strip.
        // Maximize / restore is the second button from the right (close is rightmost);
        // with only one reported button, treat the whole strip as the hit target.
        var buttonCount = EstimateButtonCount(relative);
        NativeMethods.Rect maxRelative;
        if (buttonCount <= 1)
        {
            maxRelative = relative;
        }
        else
        {
            var buttonWidth = Math.Max(1, relative.Width / buttonCount);
            maxRelative = new NativeMethods.Rect
            {
                Left = relative.Right - (buttonWidth * 2),
                Top = relative.Top,
                Right = relative.Right - buttonWidth,
                Bottom = relative.Bottom,
            };
        }

        // Small padding so hover feels closer to Win11's snap affordance.
        const int pad = 2;
        screenRect = new NativeMethods.Rect
        {
            Left = windowRect.Left + maxRelative.Left - pad,
            Top = windowRect.Top + maxRelative.Top - pad,
            Right = windowRect.Left + maxRelative.Right + pad,
            Bottom = windowRect.Top + maxRelative.Bottom + pad,
        };
        return true;
    }

    private static bool TryFromEstimate(
        IntPtr hwnd,
        in NativeMethods.Rect windowRect,
        out NativeMethods.Rect screenRect)
    {
        // Win11 caption buttons are larger than classic SM_CXSIZE metrics.
        var dpi = NativeMethods.GetDpiForWindow(hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var metricCx = Math.Max(30, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSIZE));
        var metricCy = Math.Max(24, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYSIZE));
        var cx = Math.Max(metricCx, (int)Math.Round(46 * scale));
        var cy = Math.Max(metricCy, (int)Math.Round(32 * scale));
        var border = Math.Max(0, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXBORDER));

        screenRect = new NativeMethods.Rect
        {
            Left = windowRect.Right - border - (cx * 2),
            Top = windowRect.Top + border,
            Right = windowRect.Right - border - cx,
            Bottom = windowRect.Top + border + cy,
        };
        return screenRect.Width > 0 && screenRect.Height > 0;
    }

    private static int EstimateButtonCount(in NativeMethods.Rect relative)
    {
        if (relative.Height <= 0)
        {
            return 3;
        }

        var ratio = relative.Width / (double)relative.Height;
        if (ratio < 1.6)
        {
            return 1;
        }

        if (ratio < 2.6)
        {
            return 2;
        }

        return 3;
    }
}
