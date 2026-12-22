namespace Latch.Core.Regions;

public enum ZoneNavDirection
{
    Left,
    Right,
    Up,
    Down,
}

/// <summary>
/// Pure geometry helpers for moving a window across Latch leaf zones with Win+Arrow.
/// </summary>
public static class ZoneNavigation
{
    /// <summary>
    /// Index of the leaf whose bounds contain <paramref name="x"/>,<paramref name="y"/>, or -1.
    /// </summary>
    public static int IndexContainingPoint(IReadOnlyList<RegionRect> leaves, double x, double y)
    {
        for (var i = 0; i < leaves.Count; i++)
        {
            if (leaves[i].Contains(x, y))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Best neighbor leaf in <paramref name="direction"/> from <paramref name="fromIndex"/>, or -1 if none.
    /// Prefers vertically/horizontally overlapping candidates (shared seam), then nearest center.
    /// </summary>
    public static int FindNeighborIndex(
        IReadOnlyList<RegionRect> leaves,
        int fromIndex,
        ZoneNavDirection direction)
    {
        if (leaves.Count == 0 || fromIndex < 0 || fromIndex >= leaves.Count)
        {
            return -1;
        }

        var from = leaves[fromIndex];
        var fromCx = from.X + from.Width / 2;
        var fromCy = from.Y + from.Height / 2;

        var best = -1;
        var bestPrimary = double.MaxValue;
        var bestSecondary = double.MaxValue;

        for (var i = 0; i < leaves.Count; i++)
        {
            if (i == fromIndex)
            {
                continue;
            }

            var leaf = leaves[i];
            var cx = leaf.X + leaf.Width / 2;
            var cy = leaf.Y + leaf.Height / 2;

            double primary;
            double secondary;
            switch (direction)
            {
                case ZoneNavDirection.Left:
                    if (cx >= fromCx - 0.5)
                    {
                        continue;
                    }

                    if (!ProjectionsOverlap(from.Y, from.Bottom, leaf.Y, leaf.Bottom))
                    {
                        continue;
                    }

                    primary = fromCx - cx;
                    secondary = Math.Abs(fromCy - cy);
                    break;

                case ZoneNavDirection.Right:
                    if (cx <= fromCx + 0.5)
                    {
                        continue;
                    }

                    if (!ProjectionsOverlap(from.Y, from.Bottom, leaf.Y, leaf.Bottom))
                    {
                        continue;
                    }

                    primary = cx - fromCx;
                    secondary = Math.Abs(fromCy - cy);
                    break;

                case ZoneNavDirection.Up:
                    if (cy >= fromCy - 0.5)
                    {
                        continue;
                    }

                    if (!ProjectionsOverlap(from.X, from.Right, leaf.X, leaf.Right))
                    {
                        continue;
                    }

                    primary = fromCy - cy;
                    secondary = Math.Abs(fromCx - cx);
                    break;

                case ZoneNavDirection.Down:
                    if (cy <= fromCy + 0.5)
                    {
                        continue;
                    }

                    if (!ProjectionsOverlap(from.X, from.Right, leaf.X, leaf.Right))
                    {
                        continue;
                    }

                    primary = cy - fromCy;
                    secondary = Math.Abs(fromCx - cx);
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(direction), direction, null);
            }

            if (primary < bestPrimary - 0.5
                || (Math.Abs(primary - bestPrimary) <= 0.5 && secondary < bestSecondary))
            {
                best = i;
                bestPrimary = primary;
                bestSecondary = secondary;
            }
        }

        return best;
    }

    /// <summary>
    /// Zone on another monitor that Win+Arrow should enter when leaving <paramref name="from"/>.
    /// Prefers a seam-overlapping zone, then the nearest center in <paramref name="direction"/>.
    /// </summary>
    public static int FindEntryIndex(
        RegionRect from,
        IReadOnlyList<RegionRect> leaves,
        ZoneNavDirection direction)
    {
        if (leaves.Count == 0)
        {
            return -1;
        }

        var overlapping = FindEntryIndex(from, leaves, direction, requireOverlap: true);
        if (overlapping >= 0)
        {
            return overlapping;
        }

        var nearest = FindEntryIndex(from, leaves, direction, requireOverlap: false);
        return nearest >= 0 ? nearest : 0;
    }

    private static int FindEntryIndex(
        RegionRect from,
        IReadOnlyList<RegionRect> leaves,
        ZoneNavDirection direction,
        bool requireOverlap)
    {
        var fromCx = from.X + from.Width / 2;
        var fromCy = from.Y + from.Height / 2;
        var best = -1;
        var bestPrimary = double.MaxValue;
        var bestSecondary = double.MaxValue;

        for (var i = 0; i < leaves.Count; i++)
        {
            var leaf = leaves[i];
            var cx = leaf.X + leaf.Width / 2;
            var cy = leaf.Y + leaf.Height / 2;

            double primary;
            double secondary;
            switch (direction)
            {
                case ZoneNavDirection.Left:
                    if (cx >= fromCx - 0.5)
                    {
                        continue;
                    }

                    if (requireOverlap && !ProjectionsOverlap(from.Y, from.Bottom, leaf.Y, leaf.Bottom))
                    {
                        continue;
                    }

                    primary = fromCx - cx;
                    secondary = Math.Abs(fromCy - cy);
                    break;

                case ZoneNavDirection.Right:
                    if (cx <= fromCx + 0.5)
                    {
                        continue;
                    }

                    if (requireOverlap && !ProjectionsOverlap(from.Y, from.Bottom, leaf.Y, leaf.Bottom))
                    {
                        continue;
                    }

                    primary = cx - fromCx;
                    secondary = Math.Abs(fromCy - cy);
                    break;

                case ZoneNavDirection.Up:
                    if (cy >= fromCy - 0.5)
                    {
                        continue;
                    }

                    if (requireOverlap && !ProjectionsOverlap(from.X, from.Right, leaf.X, leaf.Right))
                    {
                        continue;
                    }

                    primary = fromCy - cy;
                    secondary = Math.Abs(fromCx - cx);
                    break;

                case ZoneNavDirection.Down:
                    if (cy <= fromCy + 0.5)
                    {
                        continue;
                    }

                    if (requireOverlap && !ProjectionsOverlap(from.X, from.Right, leaf.X, leaf.Right))
                    {
                        continue;
                    }

                    primary = cy - fromCy;
                    secondary = Math.Abs(fromCx - cx);
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(direction), direction, null);
            }

            if (primary < bestPrimary - 0.5
                || (Math.Abs(primary - bestPrimary) <= 0.5 && secondary < bestSecondary))
            {
                best = i;
                bestPrimary = primary;
                bestSecondary = secondary;
            }
        }

        return best;
    }

    private static bool ProjectionsOverlap(double a0, double a1, double b0, double b1) =>
        a0 < b1 - 0.5 && b0 < a1 - 0.5;

    /// <summary>
    /// Best overlapping neighbor for expand/swap — largest shared seam length, then nearest center.
    /// </summary>
    public static int FindBestSeamNeighborIndex(IReadOnlyList<RegionRect> leaves, int fromIndex)
    {
        if (leaves.Count == 0 || fromIndex < 0 || fromIndex >= leaves.Count)
        {
            return -1;
        }

        var from = leaves[fromIndex];
        var fromCx = from.X + from.Width / 2;
        var fromCy = from.Y + from.Height / 2;
        var best = -1;
        var bestSeam = -1.0;
        var bestDist = double.MaxValue;

        for (var i = 0; i < leaves.Count; i++)
        {
            if (i == fromIndex)
            {
                continue;
            }

            var leaf = leaves[i];
            var seam = SharedSeamLength(from, leaf);
            if (seam <= 0.5)
            {
                continue;
            }

            var cx = leaf.X + leaf.Width / 2;
            var cy = leaf.Y + leaf.Height / 2;
            var dist = Math.Abs(fromCx - cx) + Math.Abs(fromCy - cy);
            if (seam > bestSeam + 0.5 || (Math.Abs(seam - bestSeam) <= 0.5 && dist < bestDist))
            {
                best = i;
                bestSeam = seam;
                bestDist = dist;
            }
        }

        return best;
    }

    /// <summary>Union of two leaf rects (axis-aligned bounding box).</summary>
    public static RegionRect Union(RegionRect a, RegionRect b)
    {
        var x = Math.Min(a.X, b.X);
        var y = Math.Min(a.Y, b.Y);
        var right = Math.Max(a.Right, b.Right);
        var bottom = Math.Max(a.Bottom, b.Bottom);
        return new RegionRect(x, y, right - x, bottom - y);
    }

    /// <summary>
    /// Indices of leaves whose centers lie inside <paramref name="bounds"/> (used when contracting a span).
    /// </summary>
    public static IReadOnlyList<int> IndicesCoveredByBounds(
        IReadOnlyList<RegionRect> leaves,
        RegionRect bounds)
    {
        var list = new List<int>();
        for (var i = 0; i < leaves.Count; i++)
        {
            var leaf = leaves[i];
            var cx = leaf.X + leaf.Width / 2;
            var cy = leaf.Y + leaf.Height / 2;
            if (bounds.Contains(cx, cy) || leaf.Intersects(bounds))
            {
                list.Add(i);
            }
        }

        return list;
    }

    private static double SharedSeamLength(RegionRect a, RegionRect b)
    {
        // Vertical seam (side-by-side)
        var verticalOverlap = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
        if (verticalOverlap > 0.5)
        {
            if (Math.Abs(a.Right - b.X) <= 1.5 || Math.Abs(b.Right - a.X) <= 1.5)
            {
                return verticalOverlap;
            }
        }

        // Horizontal seam (stacked)
        var horizontalOverlap = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X);
        if (horizontalOverlap > 0.5)
        {
            if (Math.Abs(a.Bottom - b.Y) <= 1.5 || Math.Abs(b.Bottom - a.Y) <= 1.5)
            {
                return horizontalOverlap;
            }
        }

        return 0;
    }
}
