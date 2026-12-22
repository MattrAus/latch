using System.IO;
using Latch.App.Native;
using Latch.Core.Config;

namespace Latch.App.Services;

/// <summary>
/// Soft per-exe/monitor zone memory used only as a drag / Win+Arrow hint (never hard auto-place).
/// </summary>
public sealed class SpatialMemoryService(ConfigService config)
{
    private const int MaxHints = 200;
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    public static string MakeKey(string exeName, string monitorKey) =>
        $"{exeName.Trim()}|{monitorKey.Trim()}";

    public bool IsEnabled => config.General.SoftSpatialMemory;

    public int? TryGetPreferredZone(string exeName, string monitorKey, string? activeLayoutName = null)
    {
        if (!IsEnabled || string.IsNullOrWhiteSpace(exeName) || string.IsNullOrWhiteSpace(monitorKey))
        {
            return null;
        }

        PruneExpired();
        var key = MakeKey(exeName, monitorKey);
        if (!config.SpatialHints.TryGetValue(key, out var hint))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(activeLayoutName)
            && !string.IsNullOrWhiteSpace(hint.LayoutName)
            && !string.Equals(hint.LayoutName, activeLayoutName, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return hint.ZoneIndex >= 0 ? hint.ZoneIndex : null;
    }

    public int? TryGetPreferredZone(IntPtr hwnd, string monitorKey, string? activeLayoutName = null)
    {
        var exe = TryGetExeName(hwnd);
        return exe is null ? null : TryGetPreferredZone(exe, monitorKey, activeLayoutName);
    }

    public void Remember(IntPtr hwnd, string monitorKey, int zoneIndex, string? layoutName)
    {
        if (!IsEnabled || zoneIndex < 0 || string.IsNullOrWhiteSpace(monitorKey))
        {
            return;
        }

        var exe = TryGetExeName(hwnd);
        if (exe is null)
        {
            return;
        }

        Remember(exe, monitorKey, zoneIndex, layoutName);
    }

    public void Remember(string exeName, string monitorKey, int zoneIndex, string? layoutName)
    {
        if (!IsEnabled || zoneIndex < 0 || string.IsNullOrWhiteSpace(exeName) || string.IsNullOrWhiteSpace(monitorKey))
        {
            return;
        }

        config.UpdateSpatialHint(
            MakeKey(exeName, monitorKey),
            new SpatialHintDto
            {
                ZoneIndex = zoneIndex,
                LayoutName = layoutName,
                UpdatedUtc = DateTimeOffset.UtcNow,
            },
            MaxHints);
    }

    public void ClearAll() => config.ClearSpatialHints();

    private void PruneExpired()
    {
        var cutoff = DateTimeOffset.UtcNow - MaxAge;
        config.PruneSpatialHints(cutoff, MaxHints);
    }

    private static string? TryGetExeName(IntPtr hwnd)
    {
        hwnd = WindowPlacement.GetRoot(hwnd);
        var path = ProcessPathResolver.TryGetExePath(hwnd);
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        return Path.GetFileName(path);
    }
}
