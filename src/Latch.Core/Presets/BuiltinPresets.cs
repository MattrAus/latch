using Latch.Core.Regions;

namespace Latch.Core.Presets;

public static class BuiltinPresets
{
    public static IReadOnlyList<RegionLayout> All { get; } =
    [
        TwoWayVertical(),
        TwoWayHorizontal(),
        Quarters(),
        UltraWideThreeWay(),
        TwoOnTheLeft(),
        TwoOnTheRight(),
        TwoByOneByOne(),
    ];

    public static RegionLayout TwoWayVertical() =>
        RegionLayout.FromSplit(
            "Two-way vertical",
            SplitNode.LeafSplit(SplitOrientation.Vertical, 0.5));

    public static RegionLayout TwoWayHorizontal() =>
        RegionLayout.FromSplit(
            "Two-way horizontal",
            SplitNode.LeafSplit(SplitOrientation.Horizontal, 0.5));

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
}
