namespace Latch.App.Native;

/// <summary>
/// Win11 DWM corner preference helpers. Latch forces square corners while a window is
/// latched into a zone so edges sit flush with the section (OS Snap does this for free;
/// SetWindowPos placements do not).
/// </summary>
internal static class WindowCornerPreference
{
    public static bool TryGet(IntPtr hwnd, out int preference)
    {
        preference = NativeMethods.DWMWCP_DEFAULT;
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        return NativeMethods.DwmGetWindowAttribute(
                   hwnd,
                   NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
                   out preference,
                   sizeof(int))
               == 0;
    }

    public static bool TrySet(IntPtr hwnd, int preference)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        var value = preference;
        return NativeMethods.DwmSetWindowAttribute(
                   hwnd,
                   NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
                   ref value,
                   sizeof(int))
               == 0;
    }

    public static void ApplySquare(IntPtr hwnd) =>
        TrySet(hwnd, NativeMethods.DWMWCP_DONOTROUND);
}
