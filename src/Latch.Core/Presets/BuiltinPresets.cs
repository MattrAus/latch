using Latch.Core.Regions;

namespace Latch.Core.Presets;

public static class BuiltinPresets
{
    public static IReadOnlyList<RegionLayout> All { get; } =
    [
        // 2 zones
        TwoWayHorizontal(),
        FocusLeft(),
        FocusRight(),
        TwoWayVertical(),
        // 3 zones
        ThreeColumns(),
        UltraWideThreeWay(),
        TwoByOneByOne(),
        OneByOneByTwo(),
        TwoOnTheLeft(),
        TwoOnTheRight(),
        ThreeRows(),
        // 4 zones
        Quarters(),
        FourColumns(),
        // 5 zones
        CenterWithStackedSides(),
        // 6 zones
        SixGrid(),
    ];

    private static readonly HashSet<string> BuiltinNames =
        All.Where(p => !string.IsNullOrWhiteSpace(p.Name))
            .Select(p => p.Name!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsBuiltinName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && BuiltinNames.Contains(name);

    public static RegionLayout TwoWayHorizontal() =>
        RegionLayout.FromSplit(
            "Two-way horizontal",
            SplitNode.LeafSplit(SplitOrientation.Horizontal, 0.5));

    public static RegionLayout FocusLeft() =>
        RegionLayout.FromSplit(
            "Focus left (2 : 1)",
            SplitNode.LeafSplit(SplitOrientation.Horizontal, 2.0 / 3.0));

    public static RegionLayout FocusRight() =>
        RegionLayout.FromSplit(
            "Focus right (1 : 2)",
            SplitNode.LeafSplit(SplitOrientation.Horizontal, 1.0 / 3.0));

    public static RegionLayout TwoWayVertical() =>
        RegionLayout.FromSplit(
            "Two-way vertical",
            SplitNode.LeafSplit(SplitOrientation.Vertical, 0.5));

    public static RegionLayout ThreeColumns() =>
        RegionLayout.FromSplit(
            "Three columns",
            new SplitNode
            {
                Orientation = SplitOrientation.Horizontal,
                Distance = 1.0 / 3.0,
                Child1 = null,
                Child2 = SplitNode.LeafSplit(SplitOrientation.Horizontal, 0.5),
            });

    public static RegionLayout UltraWideThreeWay() =>
        RegionLayout.FromSplit(
            "Ultra-wide three-way",
            new SplitNode
            {
                Orientation = SplitOrientation.Horizontal,
                Distance = 0.25,
                Child1 = null,
                Child2 = SplitNode.LeafSplit(SplitOrientation.Horizontal, 2.0 / 3.0),
            });

    public static RegionLayout TwoByOneByOne() =>
        RegionLayout.FromSplit(
            "2 x 1 x 1",
            new SplitNode
            {
                Orientation = SplitOrientation.Horizontal,
                Distance = 0.5,
                Child1 = null,
                Child2 = SplitNode.LeafSplit(SplitOrientation.Horizontal, 0.5),
            });

    public static RegionLayout OneByOneByTwo() =>
        RegionLayout.FromSplit(
            "1 x 1 x 2",
            new SplitNode
            {
                Orientation = SplitOrientation.Horizontal,
                Distance = 0.5,
                Child1 = SplitNode.LeafSplit(SplitOrientation.Horizontal, 0.5),
                Child2 = null,
            });

    public static RegionLayout TwoOnTheLeft() =>
        RegionLayout.FromSplit(
            "Two on the left",
            new SplitNode
            {
                Orientation = SplitOrientation.Horizontal,
                Distance = 0.25,
                Child1 = SplitNode.LeafSplit(SplitOrientation.Vertical, 0.5),
                Child2 = null,
            });

    public static RegionLayout TwoOnTheRight() =>
        RegionLayout.FromSplit(
            "Two on the right",
            new SplitNode
            {
                Orientation = SplitOrientation.Horizontal,
                Distance = 0.75,
                Child1 = null,
                Child2 = SplitNode.LeafSplit(SplitOrientation.Vertical, 0.5),
            });

    public static RegionLayout ThreeRows() =>
        RegionLayout.FromSplit(
            "Three rows",
            new SplitNode
            {
                Orientation = SplitOrientation.Vertical,
                Distance = 1.0 / 3.0,
                Child1 = null,
                Child2 = SplitNode.LeafSplit(SplitOrientation.Vertical, 0.5),
            });

    public static RegionLayout Quarters() =>
        RegionLayout.FromSplit(
            "Quarters",
            new SplitNode
            {
                Orientation = SplitOrientation.Horizontal,
                Distance = 0.5,
                Child1 = SplitNode.LeafSplit(SplitOrientation.Vertical, 0.5),
                Child2 = SplitNode.LeafSplit(SplitOrientation.Vertical, 0.5),
            });

    public static RegionLayout FourColumns() =>
        RegionLayout.FromSplit(
            "Four columns",
            new SplitNode
            {
                Orientation = SplitOrientation.Horizontal,
                Distance = 0.5,
                Child1 = SplitNode.LeafSplit(SplitOrientation.Horizontal, 0.5),
                Child2 = SplitNode.LeafSplit(SplitOrientation.Horizontal, 0.5),
            });

    public static RegionLayout CenterWithStackedSides() =>
        RegionLayout.FromSplit(
            "Center + stacked sides",
            new SplitNode
            {
                Orientation = SplitOrientation.Horizontal,
                Distance = 0.25,
                Child1 = SplitNode.LeafSplit(SplitOrientation.Vertical, 0.5),
                Child2 = new SplitNode
                {
                    Orientation = SplitOrientation.Horizontal,
                    Distance = 2.0 / 3.0,
                    Child1 = null,
                    Child2 = SplitNode.LeafSplit(SplitOrientation.Vertical, 0.5),
                },
            });

    public static RegionLayout SixGrid() =>
        RegionLayout.FromSplit(
            "Six grid",
            new SplitNode
            {
                Orientation = SplitOrientation.Vertical,
                Distance = 0.5,
                Child1 = new SplitNode
                {
                    Orientation = SplitOrientation.Horizontal,
                    Distance = 1.0 / 3.0,
                    Child1 = null,
                    Child2 = SplitNode.LeafSplit(SplitOrientation.Horizontal, 0.5),
                },
                Child2 = new SplitNode
                {
                    Orientation = SplitOrientation.Horizontal,
                    Distance = 1.0 / 3.0,
                    Child1 = null,
                    Child2 = SplitNode.LeafSplit(SplitOrientation.Horizontal, 0.5),
                },
            });

}
