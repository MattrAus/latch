using System.Collections.Concurrent;
using System.IO;
using System.Text;
using Latch.App.Native;

namespace Latch.App.Services;

public static class ProcessPathResolver
{
    private static readonly ConcurrentDictionary<uint, CacheEntry> PathCache = new();
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(8);

    public static string? TryGetExePath(IntPtr hwnd)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0)
        {
            return null;
        }

        var now = Environment.TickCount64;
        if (PathCache.TryGetValue(pid, out var cached)
            && now - cached.Tick <= CacheTtl.TotalMilliseconds)
        {
            return cached.Path;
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

            var path = sb.ToString(0, size);
            PathCache[pid] = new CacheEntry(path, now);
            return path;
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

    private readonly record struct CacheEntry(string Path, long Tick);
}
