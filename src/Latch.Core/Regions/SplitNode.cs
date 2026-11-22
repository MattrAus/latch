namespace Latch.Core.Regions;

/// <summary>
/// Binary split tree node. Null children mean leaf regions on each side of the divider.
/// Distance is the fraction of the parent span given to child1 (0..1).
/// Horizontal: split left|right. Vertical: split top|bottom.
/// </summary>
public sealed class SplitNode
{
    public SplitOrientation Orientation { get; init; }

    public double Distance { get; init; } = 0.5;

    public SplitNode? Child1 { get; init; }

    public SplitNode? Child2 { get; init; }

    public static SplitNode LeafSplit(SplitOrientation orientation, double distance = 0.5) =>
        new()
        {
            Orientation = orientation,
            Distance = ClampDistance(distance),
            Child1 = null,
            Child2 = null,
        };

    public static double ClampDistance(double distance) =>
        Math.Clamp(distance, 0.05, 0.95);
}
