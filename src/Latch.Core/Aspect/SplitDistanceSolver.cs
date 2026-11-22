using Latch.Core.Regions;

namespace Latch.Core.Aspect;

/// <summary>
/// Computes and snaps split distances so child panes match common aspect ratios.
/// </summary>
public static class SplitDistanceSolver
{
    /// <summary>
    /// Distance (0..1 for child1) that makes the first pane match <paramref name="target"/> aspect.
    /// Horizontal = left/right columns; Vertical = top/bottom rows.
    /// </summary>
    public static double? DistanceForFirstPane(
        RegionRect parent,
        SplitOrientation orientation,
        AspectRatio target)
    {
        if (parent.Width <= 0 || parent.Height <= 0)
        {
            return null;
        }

        double distance = orientation switch
        {
            SplitOrientation.Horizontal => (target.Value * parent.Height) / parent.Width,
            SplitOrientation.Vertical => parent.Width / (target.Value * parent.Height),
            _ => throw new ArgumentOutOfRangeException(nameof(orientation), orientation, null),
        };

        if (distance is < 0.05 or > 0.95)
        {
            return null;
        }

        return distance;
    }

    /// <summary>
    /// Snap a raw divider distance to the nearest distance that yields a common aspect on either pane.
    /// </summary>
    public static SplitSnapResult SnapDistance(
        RegionRect parent,
        SplitOrientation orientation,
        double rawDistance,
        double maxDistanceDelta = 0.08,
        IReadOnlyList<AspectRatio>? candidates = null)
    {
        rawDistance = SplitNode.ClampDistance(rawDistance);
        candidates ??= CommonAspectRatios.All;

        SplitSnapResult? best = null;
        foreach (var ratio in candidates)
        {
            Consider(ratio, firstPane: true);
            Consider(ratio, firstPane: false);
        }

        return best ?? new SplitSnapResult(rawDistance, snapped: false, null, null);

        void Consider(AspectRatio ratio, bool firstPane)
        {
            double? distance = firstPane
                ? DistanceForFirstPane(parent, orientation, ratio)
                : DistanceForSecondPane(parent, orientation, ratio);

            if (distance is null)
            {
                return;
            }

            var delta = Math.Abs(distance.Value - rawDistance);
            if (delta > maxDistanceDelta)
            {
                return;
            }

            // Prefer landscape ratios for column splits and portrait for row splits.
            var orientationBias = orientation switch
            {
                SplitOrientation.Horizontal => ratio.Value >= 1.0 ? 0.0 : 0.02,
                SplitOrientation.Vertical => ratio.Value <= 1.0 ? 0.0 : 0.02,
                _ => 0.0,
            };
            var score = delta + orientationBias;

            if (best is null || score < best.DistanceDelta)
            {
                best = new SplitSnapResult(
                    SplitNode.ClampDistance(distance.Value),
                    snapped: true,
                    ratio,
                    firstPane ? PaneSide.First : PaneSide.Second)
                {
                    DistanceDelta = score,
                };
            }
        }
    }

    public static double? DistanceForSecondPane(
        RegionRect parent,
        SplitOrientation orientation,
        AspectRatio target)
    {
        // child2 fraction of parent = 1 - d; solve for d so child2 has target aspect.
        if (parent.Width <= 0 || parent.Height <= 0)
        {
            return null;
        }

        double secondFraction = orientation switch
        {
            SplitOrientation.Horizontal => (target.Value * parent.Height) / parent.Width,
            SplitOrientation.Vertical => parent.Width / (target.Value * parent.Height),
            _ => throw new ArgumentOutOfRangeException(nameof(orientation), orientation, null),
        };

        var distance = 1.0 - secondFraction;
        if (distance is < 0.05 or > 0.95)
        {
            return null;
        }

        return distance;
    }

    /// <summary>
    /// Equal-width columns (or equal-height rows) — perfectly spaced, ignoring aspect.
    /// </summary>
    public static RegionLayout EqualSplits(SplitOrientation orientation, int count, string? name = null)
    {
        if (count < 2)
        {
            return RegionLayout.FullMonitor(name);
        }

        SplitNode Build(int remaining)
        {
            if (remaining == 2)
            {
                return SplitNode.LeafSplit(orientation, 0.5);
            }

            var firstFraction = 1.0 / remaining;
            return new SplitNode
            {
                Orientation = orientation,
                Distance = firstFraction,
                Child1 = null,
                Child2 = Build(remaining - 1),
            };
        }

        return RegionLayout.FromSplit(name ?? $"Equal-{count}", Build(count));
    }

    /// <summary>
    /// Prefer N equal columns whose cell aspect is closest to a common ratio for this monitor.
    /// </summary>
    public static RegionLayout BestEqualColumns(RegionRect monitor, int minColumns = 2, int maxColumns = 4)
    {
        minColumns = Math.Max(2, minColumns);
        maxColumns = Math.Max(minColumns, maxColumns);

        var bestCount = minColumns;
        var bestScore = double.MaxValue;

        for (var n = minColumns; n <= maxColumns; n++)
        {
            var cellW = monitor.Width / n;
            var cellAspect = cellW / monitor.Height;
            var score = CommonAspectRatios.All
                .Select(r => Math.Abs(Math.Log(cellAspect / r.Value)))
                .Min();

            if (score < bestScore)
            {
                bestScore = score;
                bestCount = n;
            }
        }

        return EqualSplits(SplitOrientation.Horizontal, bestCount, $"{bestCount}-column");
    }
}

public enum PaneSide
{
    First,
    Second,
}

public sealed class SplitSnapResult
{
    public SplitSnapResult(
        double distance,
        bool snapped,
        AspectRatio? matchedRatio,
        PaneSide? matchedPane)
    {
        Distance = distance;
        Snapped = snapped;
        MatchedRatio = matchedRatio;
        MatchedPane = matchedPane;
    }

    public double Distance { get; }

    public bool Snapped { get; }

    public AspectRatio? MatchedRatio { get; }

    public PaneSide? MatchedPane { get; }

    public double DistanceDelta { get; init; }
}
