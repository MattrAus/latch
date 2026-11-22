namespace Latch.Core.Regions;

/// <summary>
/// Named layout: either a full-monitor leaf (null Splits) or a split tree.
/// </summary>
public sealed class RegionLayout
{
    public string? Name { get; init; }

    public SplitNode? Splits { get; init; }

    public static RegionLayout FullMonitor(string? name = null) =>
        new() { Name = name, Splits = null };

    public static RegionLayout FromSplit(string? name, SplitNode splits) =>
        new() { Name = name, Splits = splits };
}
