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

    private static bool ProjectionsOverlap(double a0, double a1, double b0, double b1) =>
        a0 < b1 - 0.5 && b0 < a1 - 0.5;
}
