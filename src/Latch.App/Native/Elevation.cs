using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Latch.App.Native;

public static class Elevation
{
    private static readonly bool CurrentProcessElevated = ComputeCurrentProcessElevated();

    public static bool IsCurrentProcessElevated() => CurrentProcessElevated;

    private static bool ComputeCurrentProcessElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>
    /// Best-effort: if we cannot open the process for limited query, it may be higher integrity.
    /// </summary>
    public static bool LooksInaccessible(IntPtr hwnd)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0)
        {
            return true;
        }

        var handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero)
        {
            return true;
        }

        NativeMethods.CloseHandle(handle);
        return false;
    }
}
