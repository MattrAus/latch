namespace Latch.Core.Regions;

/// <summary>
/// Picks the next physical display for Win+Arrow when a window is already on the
/// outer zone of its current monitor. Bounds are desktop coordinates (Windows Display Settings order).
/// </summary>
public static class MonitorArrangement
{
    /// <summary>
    /// Index of the monitor that shares an edge with <paramref name="fromIndex"/> in
    /// <paramref name="direction"/>, or -1. Diagonal-only neighbors are ignored.
    /// </summary>
    public static int FindAdjacentIndex(
        IReadOnlyList<RegionRect> bounds,
        int fromIndex,
        ZoneNavDirection direction)
    {
        if (bounds.Count == 0 || fromIndex < 0 || fromIndex >= bounds.Count)
        {
            return -1;
        }

        var from = bounds[fromIndex];
        var fromCx = from.X + from.Width / 2;
        var fromCy = from.Y + from.Height / 2;
        var best = -1;
        var bestGap = double.MaxValue;
        var bestOverlap = -1.0;

        for (var i = 0; i < bounds.Count; i++)
        {
            if (i == fromIndex)
            {
                continue;
            }

            var candidate = bounds[i];
            var cx = candidate.X + candidate.Width / 2;
            var cy = candidate.Y + candidate.Height / 2;
            double gap;
            double overlap;
            switch (direction)
            {
                case ZoneNavDirection.Left:
                    if (cx >= fromCx - 0.5)
                    {
                        continue;
                    }

                    overlap = Overlap(from.Y, from.Bottom, candidate.Y, candidate.Bottom);
                    gap = from.X - candidate.Right;
                    break;

                case ZoneNavDirection.Right:
                    if (cx <= fromCx + 0.5)
                    {
                        continue;
                    }

                    overlap = Overlap(from.Y, from.Bottom, candidate.Y, candidate.Bottom);
                    gap = candidate.X - from.Right;
                    break;

                case ZoneNavDirection.Up:
                    if (cy >= fromCy - 0.5)
                    {
                        continue;
                    }

                    overlap = Overlap(from.X, from.Right, candidate.X, candidate.Right);
                    gap = from.Y - candidate.Bottom;
                    break;

                case ZoneNavDirection.Down:
                    if (cy <= fromCy + 0.5)
                    {
                        continue;
                    }

                    overlap = Overlap(from.X, from.Right, candidate.X, candidate.Right);
                    gap = candidate.Y - from.Bottom;
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(direction), direction, null);
            }

            // Require a shared edge. A monitor that only sits on a diagonal is not "next".
            if (overlap <= 0.5)
            {
                continue;
            }

            if (gap < bestGap - 0.5
                || (Math.Abs(gap - bestGap) <= 0.5 && overlap > bestOverlap))
            {
                best = i;
                bestGap = gap;
                bestOverlap = overlap;
            }
        }

        return best;
    }

    private static double Overlap(double a0, double a1, double b0, double b1) =>
        Math.Min(a1, b1) - Math.Max(a0, b0);
}
