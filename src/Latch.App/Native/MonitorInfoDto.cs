using Latch.Core.Regions;

namespace Latch.App.Native;

public sealed record MonitorInfoDto(
    string Key,
    string DeviceName,
    IntPtr Handle,
    RegionRect Bounds,
    RegionRect WorkArea,
    bool IsPrimary);
