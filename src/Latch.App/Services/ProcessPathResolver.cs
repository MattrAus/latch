using System.IO;
using System.Text;
using Latch.App.Native;

namespace Latch.App.Services;

public static class ProcessPathResolver
{
    public static string? TryGetExePath(IntPtr hwnd)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0)
        {
            return null;
        }

        var handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            if (!NativeMethods.QueryFullProcessImageName(handle, 0, sb, ref size))
            {
                return null;
            }

            return sb.ToString(0, size);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    public static string? TryGetExeName(IntPtr hwnd)
    {
        var path = TryGetExePath(hwnd);
        return path is null ? null : Path.GetFileName(path);
    }
}
