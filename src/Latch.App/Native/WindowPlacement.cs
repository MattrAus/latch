using System.Runtime.InteropServices;
using Latch.Core.Regions;

namespace Latch.App.Native;

public static class WindowPlacement
{
    public static bool TryGetOuterRect(IntPtr hwnd, out RegionRect outer)
    {
        outer = default;
        if (!NativeMethods.GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        outer = new RegionRect(rect.Left, rect.Top, rect.Width, rect.Height);
        return true;
    }

    /// <summary>
    /// Compute SetWindowPos outer rect so the DWM visible frame matches <paramref name="visibleTarget"/>.
    /// </summary>
    public static bool TryGetOuterRectForVisibleBounds(IntPtr hwnd, RegionRect visibleTarget, out RegionRect outer)
    {
        outer = visibleTarget;
        if (!NativeMethods.GetWindowRect(hwnd, out var windowRect))
        {
            return false;
        }

        var frame = windowRect;
        var hr = NativeMethods.DwmGetWindowAttribute(
            hwnd,
            NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS,
            out NativeMethods.Rect frameRect,
            Marshal.SizeOf<NativeMethods.Rect>());
        if (hr == 0)
        {
            frame = frameRect;
        }

        var leftPad = frame.Left - windowRect.Left;
        var topPad = frame.Top - windowRect.Top;
        var rightPad = windowRect.Right - frame.Right;
        var bottomPad = windowRect.Bottom - frame.Bottom;

        outer = new RegionRect(
            visibleTarget.X - leftPad,
            visibleTarget.Y - topPad,
            visibleTarget.Width + leftPad + rightPad,
            visibleTarget.Height + topPad + bottomPad);
        return true;
    }

    public static bool TryGetVisibleBounds(IntPtr hwnd, out RegionRect visible)
    {
        visible = default;
        var hr = NativeMethods.DwmGetWindowAttribute(
            hwnd,
            NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS,
            out NativeMethods.Rect frame,
            System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.Rect>());
        if (hr == 0)
        {
            visible = new RegionRect(frame.Left, frame.Top, frame.Width, frame.Height);
            return true;
        }

        if (!NativeMethods.GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        visible = new RegionRect(rect.Left, rect.Top, rect.Width, rect.Height);
        return true;
    }

    /// <summary>
    /// Captures the window's normal unmaximized visible bounds. When <paramref name="hwnd"/> is currently
    /// maximized or minimized, reads <c>WINDOWPLACEMENT.rcNormalPosition</c> and converts workspace outer
    /// coordinates into screen-space DWM visible bounds.
    /// </summary>
    public static bool TryGetPreMaximizeVisibleBounds(IntPtr hwnd, out RegionRect visible)
    {
        visible = default;
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        if (!NativeMethods.IsZoomed(hwnd) && !NativeMethods.IsIconic(hwnd))
        {
            return TryGetVisibleBounds(hwnd, out visible);
        }

        var wp = new NativeMethods.WINDOWPLACEMENT
        {
            length = Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>(),
        };

        if (!NativeMethods.GetWindowPlacement(hwnd, ref wp)
            || wp.rcNormalPosition.Width <= 0
            || wp.rcNormalPosition.Height <= 0)
        {
            return TryGetVisibleBounds(hwnd, out visible);
        }

        var offsetX = 0;
        var offsetY = 0;
        var exStyle = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_EXSTYLE);
        if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) == 0)
        {
            var hMon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            var mi = new NativeMethods.MonitorInfoEx
            {
                cbSize = Marshal.SizeOf<NativeMethods.MonitorInfoEx>(),
                szDevice = string.Empty,
            };
            if (hMon != IntPtr.Zero && NativeMethods.GetMonitorInfo(hMon, ref mi))
            {
                offsetX = mi.rcWork.Left - mi.rcMonitor.Left;
                offsetY = mi.rcWork.Top - mi.rcMonitor.Top;
            }
        }

        var outerX = wp.rcNormalPosition.Left + offsetX;
        var outerY = wp.rcNormalPosition.Top + offsetY;
        var outerW = wp.rcNormalPosition.Width;
        var outerH = wp.rcNormalPosition.Height;

        var style = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_STYLE);
        var pad = 0;
        if ((style & NativeMethods.WS_THICKFRAME) != 0)
        {
            var dpi = NativeMethods.GetDpiForWindow(hwnd);
            if (dpi == 0)
            {
                dpi = 96;
            }

            var rawFrame = NativeMethods.GetSystemMetricsForDpi(NativeMethods.SM_CXSIZEFRAME, dpi)
                           + NativeMethods.GetSystemMetricsForDpi(NativeMethods.SM_CXPADDEDBORDER, dpi);
            var border = Math.Max(1, NativeMethods.GetSystemMetricsForDpi(NativeMethods.SM_CXBORDER, dpi));
            pad = Math.Max(0, rawFrame - border);
        }

        if (pad > 0 && outerW > (pad * 2) + 32 && outerH > pad + 32)
        {
            visible = new RegionRect(outerX + pad, outerY, outerW - (pad * 2), outerH - pad);
            return true;
        }

        visible = new RegionRect(outerX, outerY, outerW, outerH);
        return true;
    }

    public static bool IsCloaked(IntPtr hwnd)
    {
        var hr = NativeMethods.DwmGetWindowAttribute(
            hwnd,
            NativeMethods.DWMWA_CLOAKED,
            out int cloaked,
            sizeof(int));
        return hr == 0 && cloaked != 0;
    }

    public static IntPtr GetRoot(IntPtr hwnd)
    {
        var root = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        return root == IntPtr.Zero ? hwnd : root;
    }

    public static bool TryGetCenter(IntPtr hwnd, out int x, out int y)
    {
        x = 0;
        y = 0;
        if (!TryGetVisibleBounds(hwnd, out var bounds) || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return false;
        }

        x = (int)(bounds.X + bounds.Width / 2);
        y = (int)(bounds.Y + bounds.Height / 2);
        return true;
    }

    public static bool RectApproximatelyEquals(RegionRect a, RegionRect b, double tolerance = 2)
    {
        return Math.Abs(a.X - b.X) <= tolerance
               && Math.Abs(a.Y - b.Y) <= tolerance
               && Math.Abs(a.Width - b.Width) <= tolerance
               && Math.Abs(a.Height - b.Height) <= tolerance;
    }
}
