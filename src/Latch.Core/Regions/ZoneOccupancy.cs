namespace Latch.Core.Regions;

/// <summary>
/// Pure helpers for preferring empty Latch zones during drag / Win+Arrow (gentle packing, not tiling).
/// </summary>
public static class ZoneOccupancy
{
    public const double DefaultMagnetPx = 48;

    /// <summary>
    /// Zone indices that contain at least one window center (excluding <paramref name="excludeZoneIfOnlySelf"/>).
    /// </summary>
    public static HashSet<int> BuildOccupiedSet(
        IReadOnlyList<RegionRect> leaves,
        IEnumerable<(double X, double Y)> windowCenters)
    {
        var occupied = new HashSet<int>();
        foreach (var (x, y) in windowCenters)
        {
            var idx = ZoneNavigation.IndexContainingPoint(leaves, x, y);
            if (idx >= 0)
            {
                occupied.Add(idx);
            }
        }

        return occupied;
    }

    /// <summary>
    /// Prefer an empty neighbor in <paramref name="direction"/>; fall back to the normal neighbor pick.
    /// </summary>
    public static int FindNeighborPreferEmpty(
        IReadOnlyList<RegionRect> leaves,
        int fromIndex,
        ZoneNavDirection direction,
        IReadOnlySet<int> occupied)
    {
        var normal = ZoneNavigation.FindNeighborIndex(leaves, fromIndex, direction);
        if (normal < 0 || occupied.Count == 0 || !occupied.Contains(normal))
        {
            return normal;
        }

        var from = leaves[fromIndex];
        var fromCx = from.X + from.Width / 2;
        var fromCy = from.Y + from.Height / 2;
        var best = -1;
        var bestPrimary = double.MaxValue;
        var bestSecondary = double.MaxValue;

        for (var i = 0; i < leaves.Count; i++)
        {
            if (i == fromIndex || occupied.Contains(i))
            {
                continue;
            }

            var leaf = leaves[i];
            var cx = leaf.X + leaf.Width / 2;
            var cy = leaf.Y + leaf.Height / 2;
            if (!IsInDirection(fromCx, fromCy, cx, cy, from, leaf, direction))
            {
                continue;
            }

            var primary = Math.Abs(fromCx - cx) + Math.Abs(fromCy - cy);
            var secondary = direction is ZoneNavDirection.Left or ZoneNavDirection.Right
                ? Math.Abs(fromCy - cy)
                : Math.Abs(fromCx - cx);
            if (primary < bestPrimary - 0.5
                || (Math.Abs(primary - bestPrimary) <= 0.5 && secondary < bestSecondary))
            {
                best = i;
                bestPrimary = primary;
                bestSecondary = secondary;
            }
        }

        return best >= 0 ? best : normal;
    }

    /// <summary>
    /// If the current pick is occupied, bias to an adjacent empty zone near the cursor.
    /// Seam multi-zone spans are left unchanged by the caller.
    /// </summary>
    public static int BiasDragPickTowardEmpty(
        IReadOnlyList<RegionRect> leaves,
        int pickedIndex,
        double cursorX,
        double cursorY,
        IReadOnlySet<int> occupied,
        double magnetPx = DefaultMagnetPx)
    {
        if (pickedIndex < 0
            || pickedIndex >= leaves.Count
            || occupied.Count == 0
            || !occupied.Contains(pickedIndex))
        {
            return pickedIndex;
        }

        var best = pickedIndex;
        var bestDist = double.MaxValue;
        for (var i = 0; i < leaves.Count; i++)
        {
            if (occupied.Contains(i) || i == pickedIndex)
            {
                continue;
            }

            if (!SharesEdge(leaves[pickedIndex], leaves[i], tolerancePx: 12))
            {
                continue;
            }

            var leaf = leaves[i];
            var cx = Math.Clamp(cursorX, leaf.X, leaf.Right);
            var cy = Math.Clamp(cursorY, leaf.Y, leaf.Bottom);
            var dist = Math.Sqrt((cursorX - cx) * (cursorX - cx) + (cursorY - cy) * (cursorY - cy));
            if (dist <= magnetPx && dist < bestDist)
            {
                best = i;
                bestDist = dist;
            }
        }

        return best;
    }

    /// <summary>
    /// Soft spatial memory magnet: if the cursor is near the preferred zone, prefer it unless
    /// the pointer is clearly deep inside another zone.
    /// </summary>
    public static int BiasDragPickTowardPreferred(
        IReadOnlyList<RegionRect> leaves,
        int pickedIndex,
        int preferredIndex,
        double cursorX,
        double cursorY,
        double magnetPx = DefaultMagnetPx)
    {
        if (preferredIndex < 0
            || preferredIndex >= leaves.Count
            || preferredIndex == pickedIndex)
        {
            return pickedIndex;
        }

        var preferred = leaves[preferredIndex];
        if (preferred.Contains(cursorX, cursorY))
        {
            return preferredIndex;
        }

        var deepInsideOther = pickedIndex >= 0
                              && pickedIndex < leaves.Count
                              && DistanceToEdge(leaves[pickedIndex], cursorX, cursorY) > magnetPx;
        if (deepInsideOther)
        {
            return pickedIndex;
        }

        var dist = DistanceToRect(preferred, cursorX, cursorY);
        return dist <= magnetPx ? preferredIndex : pickedIndex;
    }

    private static bool IsInDirection(
        double fromCx,
        double fromCy,
        double cx,
        double cy,
        RegionRect from,
        RegionRect leaf,
        ZoneNavDirection direction)
    {
        return direction switch
        {
            ZoneNavDirection.Left => cx < fromCx - 0.5
                                     && ProjectionsOverlap(from.Y, from.Bottom, leaf.Y, leaf.Bottom),
            ZoneNavDirection.Right => cx > fromCx + 0.5
                                      && ProjectionsOverlap(from.Y, from.Bottom, leaf.Y, leaf.Bottom),
            ZoneNavDirection.Up => cy < fromCy - 0.5
                                   && ProjectionsOverlap(from.X, from.Right, leaf.X, leaf.Right),
            ZoneNavDirection.Down => cy > fromCy + 0.5
                                     && ProjectionsOverlap(from.X, from.Right, leaf.X, leaf.Right),
            _ => false,
        };
    }

    private static bool SharesEdge(RegionRect a, RegionRect b, double tolerancePx)
    {
        var vertical =
            (Math.Abs(a.Right - b.X) <= tolerancePx || Math.Abs(b.Right - a.X) <= tolerancePx)
            && ProjectionsOverlap(a.Y, a.Bottom, b.Y, b.Bottom);
        if (vertical)
        {
            return true;
        }

        return (Math.Abs(a.Bottom - b.Y) <= tolerancePx || Math.Abs(b.Bottom - a.Y) <= tolerancePx)
               && ProjectionsOverlap(a.X, a.Right, b.X, b.Right);
    }

    private static bool ProjectionsOverlap(double a0, double a1, double b0, double b1) =>
        a0 < b1 - 0.5 && b0 < a1 - 0.5;

    private static double DistanceToRect(RegionRect rect, double x, double y)
    {
        var cx = Math.Clamp(x, rect.X, rect.Right);
        var cy = Math.Clamp(y, rect.Y, rect.Bottom);
        return Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
    }

    private static double DistanceToEdge(RegionRect rect, double x, double y)
    {
        var dx = Math.Min(x - rect.X, rect.Right - x);
        var dy = Math.Min(y - rect.Y, rect.Bottom - y);
        return Math.Min(dx, dy);
    }
}
