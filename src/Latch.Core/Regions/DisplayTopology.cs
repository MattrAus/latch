namespace Latch.Core.Regions;

/// <summary>Desktop geometry for one monitor, independent of Win32 handles.</summary>
public readonly record struct MonitorSnapshot(
    string Key,
    RegionRect Bounds,
    RegionRect WorkArea,
    bool IsPrimary);

public sealed record DisplayTopologyChange(
    IReadOnlyList<string> RemovedKeys,
    IReadOnlyList<string> AddedKeys,
    IReadOnlyList<string> ResizedKeys)
{
    public bool HasChanges =>
        RemovedKeys.Count > 0 || AddedKeys.Count > 0 || ResizedKeys.Count > 0;
}

/// <summary>
/// Compares monitor snapshots so Latch can drop stale overlay bounds after hot-plug or DPI changes.
/// </summary>
public static class DisplayTopology
{
    public static DisplayTopologyChange Diff(
        IReadOnlyList<MonitorSnapshot> before,
        IReadOnlyList<MonitorSnapshot> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var beforeByKey = Index(before);
        var afterByKey = Index(after);

        var removed = beforeByKey.Keys
            .Where(key => !afterByKey.ContainsKey(key))
            .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var added = afterByKey.Keys
            .Where(key => !beforeByKey.ContainsKey(key))
            .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var resized = beforeByKey.Keys
            .Where(key => afterByKey.TryGetValue(key, out var next) && !SameGeometry(beforeByKey[key], next))
            .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new DisplayTopologyChange(removed, added, resized);
    }

    public static IReadOnlyList<RegionRect> BoundsOf(IReadOnlyList<MonitorSnapshot> monitors) =>
        monitors.Select(m => m.Bounds).ToArray();

    private static Dictionary<string, MonitorSnapshot> Index(IReadOnlyList<MonitorSnapshot> monitors)
    {
        var map = new Dictionary<string, MonitorSnapshot>(StringComparer.OrdinalIgnoreCase);
        foreach (var monitor in monitors)
        {
            if (string.IsNullOrWhiteSpace(monitor.Key))
            {
                continue;
            }

            map[monitor.Key] = monitor;
        }

        return map;
    }

    private static bool SameGeometry(MonitorSnapshot left, MonitorSnapshot right) =>
        left.IsPrimary == right.IsPrimary
        && SameRect(left.Bounds, right.Bounds)
        && SameRect(left.WorkArea, right.WorkArea);

    private static bool SameRect(RegionRect left, RegionRect right) =>
        NearlyEqual(left.X, right.X)
        && NearlyEqual(left.Y, right.Y)
        && NearlyEqual(left.Width, right.Width)
        && NearlyEqual(left.Height, right.Height);

    private static bool NearlyEqual(double left, double right) => Math.Abs(left - right) < 0.5;
}
