using System.Runtime.InteropServices;
using Latch.Core.Regions;

namespace Latch.App.Native;

public sealed class MonitorService
{
    private readonly object _gate = new();
    private IReadOnlyList<MonitorInfoDto> _cache = [];
    private bool _dirty = true;

    public event Action? Changed;

    public void Invalidate()
    {
        lock (_gate)
        {
            _dirty = true;
        }

        Changed?.Invoke();
    }

    public IReadOnlyList<MonitorInfoDto> GetMonitors()
    {
        lock (_gate)
        {
            if (!_dirty && _cache.Count > 0)
            {
                return _cache;
            }

            _cache = Enumerate();
            _dirty = false;
            return _cache;
        }
    }

    public MonitorInfoDto? FromHandle(IntPtr hMonitor)
    {
        var monitors = GetMonitors();
        return monitors.FirstOrDefault(m => m.Handle == hMonitor)
               ?? monitors.FirstOrDefault(m => m.IsPrimary)
               ?? monitors.FirstOrDefault();
    }

    public MonitorInfoDto? FromWindow(IntPtr hwnd)
    {
        var hMon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        return FromHandle(hMon);
    }

    public MonitorInfoDto? FromCursor()
    {
        if (!NativeMethods.GetCursorPos(out var pt))
        {
            var monitors = GetMonitors();
            return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
        }

        return FromPoint(pt.X, pt.Y);
    }

    public MonitorInfoDto? FromPoint(int x, int y)
    {
        var hMon = NativeMethods.MonitorFromPoint(
            new NativeMethods.POINT { X = x, Y = y },
            NativeMethods.MONITOR_DEFAULTTONEAREST);
        return FromHandle(hMon);
    }

    public MonitorInfoDto? FromKey(string key) =>
        GetMonitors().FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<MonitorSnapshot> Snapshot() =>
        GetMonitors()
            .Select(m => new MonitorSnapshot(m.Key, m.Bounds, m.WorkArea, m.IsPrimary))
            .ToArray();

    private static IReadOnlyList<MonitorInfoDto> Enumerate()
    {
        var list = new List<MonitorInfoDto>();
        NativeMethods.EnumDisplayMonitors(
            IntPtr.Zero,
            IntPtr.Zero,
            (IntPtr hMonitor, IntPtr _, ref NativeMethods.Rect _, IntPtr _) =>
            {
                var info = new NativeMethods.MonitorInfoEx
                {
                    cbSize = Marshal.SizeOf<NativeMethods.MonitorInfoEx>(),
                    szDevice = string.Empty,
                };
                if (!NativeMethods.GetMonitorInfo(hMonitor, ref info))
                {
                    return true;
                }

                var bounds = ToRegion(info.rcMonitor);
                var work = ToRegion(info.rcWork);
                var primary = (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0;
                var device = string.IsNullOrWhiteSpace(info.szDevice)
                    ? $"\\\\.\\DISPLAY{list.Count + 1}"
                    : info.szDevice.Trim();
                // Stable-ish key: device name; fall back includes size for unnamed.
                var key = device;
                list.Add(new MonitorInfoDto(key, device, hMonitor, bounds, work, primary));
                return true;
            },
            IntPtr.Zero);

        return list;
    }

    private static RegionRect ToRegion(NativeMethods.Rect r) =>
        new(r.Left, r.Top, r.Width, r.Height);
}
