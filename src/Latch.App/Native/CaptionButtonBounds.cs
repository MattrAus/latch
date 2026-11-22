namespace Latch.App.Native;

/// <summary>
/// Estimates the maximize / restore caption-button hit target for out-of-process hover detection.
/// Limitations vs real Win11 Snap Layouts:
/// - Custom / client-drawn title bars (Electron, Chromium, WinUI, Office) often omit or misreport
///   DWMWA_CAPTION_BUTTON_BOUNDS; we fall back to a top-right frame estimate that can miss or be loose.
/// - We never hook ShellExperienceHost / Explorer — Latch's flyout is a separate overlay and may
///   appear alongside the native Win11 menu when both features are enabled.
/// - Only classic WS_MAXIMIZEBOX windows are targeted; windows without a maximize button are skipped.
/// </summary>
internal static class CaptionButtonBounds
{
    private const int DwmOk = 0;

    /// <summary>
    /// Returns screen-space bounds for the maximize / restore button when available.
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

        return TryFromEstimate(windowRect, out screenRect);
    }

    public static bool ContainsPoint(in NativeMethods.Rect rect, int x, int y) =>
        x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom;

    private static bool TryFromDwm(IntPtr hwnd, in NativeMethods.Rect windowRect, out NativeMethods.Rect screenRect)
    {
        screenRect = default;
        var hr = NativeMethods.DwmGetWindowAttribute(
            hwnd,
            NativeMethods.DWMWA_CAPTION_BUTTON_BOUNDS,
            out NativeMethods.Rect relative,
            System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.Rect>());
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

    private static bool TryFromEstimate(in NativeMethods.Rect windowRect, out NativeMethods.Rect screenRect)
    {
        // Fallback when DWM caption bounds are unavailable: assume standard Win11 button sizing
        // near the top-right of the outer frame (close rightmost, maximize immediately left of it).
        var cx = Math.Max(30, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSIZE));
        var cy = Math.Max(24, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYSIZE));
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
