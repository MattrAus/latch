using Latch.Core.Presets;
using Latch.Core.Regions;

namespace Latch.Core.Tests;

public class RegionGeometryTests
{
    private static readonly RegionRect Monitor = new(0, 0, 1000, 1000);

    [Fact]
    public void FullMonitor_YieldsSingleLeaf()
    {
        var leaves = RegionGeometry.Flatten(RegionLayout.FullMonitor(), Monitor);
        Assert.Single(leaves);
        Assert.Equal(Monitor, leaves[0]);
    }

    [Fact]
    public void TwoWayHorizontal_SplitsLeftRight()
    {
        var leaves = RegionGeometry.Flatten(BuiltinPresets.TwoWayHorizontal(), Monitor);
        Assert.Equal(2, leaves.Count);
        Assert.Equal(new RegionRect(0, 0, 500, 1000), leaves[0]);
        Assert.Equal(new RegionRect(500, 0, 500, 1000), leaves[1]);
    }

    [Fact]
    public void Quarters_YieldsFourEqualRegions()
    {
        var leaves = RegionGeometry.Flatten(BuiltinPresets.Quarters(), Monitor);
        Assert.Equal(4, leaves.Count);
        Assert.All(leaves, leaf =>
        {
            Assert.Equal(500, leaf.Width);
            Assert.Equal(500, leaf.Height);
        });
    }

    [Fact]
    public void UltraWideThreeWay_YieldsThreeColumns()
    {
        var leaves = RegionGeometry.Flatten(BuiltinPresets.UltraWideThreeWay(), Monitor);
        Assert.Equal(3, leaves.Count);
        Assert.Equal(250, leaves[0].Width, precision: 5);
        Assert.Equal(500, leaves[1].Width, precision: 5);
        Assert.Equal(250, leaves[2].Width, precision: 5);
    }

    [Fact]
    public void HitTest_FindsLeafUnderPoint()
    {
        var layout = BuiltinPresets.TwoWayHorizontal();
        var hit = RegionGeometry.HitTest(layout, Monitor, 750, 100);
        Assert.NotNull(hit);
        Assert.Equal(500, hit.Value.X);
    }

    [Fact]
    public void Flatten_AdjacentLeavesShareEdges_NoGaps()
    {
        var leaves = RegionGeometry.Flatten(BuiltinPresets.Quarters(), Monitor);
        Assert.Equal(4, leaves.Count);
        Assert.Equal(1000, leaves.Sum(l => l.Width * l.Height) / 1000.0, precision: 0);
        // Left column: top/bottom share horizontal edge; left/right tops share vertical edge
        Assert.Equal(leaves[0].Bottom, leaves[1].Y);
        Assert.Equal(leaves[0].Right, leaves[2].X);
    }

    [Fact]
    public void RemoveLeafAtPath_CollapsesParentSplitToThreeZones()
    {
        var quarters = BuiltinPresets.Quarters();
        var leaves = RegionGeometry.CollectLeaves(quarters, Monitor);
        Assert.Equal(4, leaves.Count);

        var merged = RegionGeometry.RemoveLeafAtPath(quarters, leaves[0].Path);
        var remaining = RegionGeometry.Flatten(merged, Monitor);
        Assert.Equal(3, remaining.Count);
        // Left half merged into full height (500 x 1000)
        Assert.Equal(new RegionRect(0, 0, 500, 1000), remaining[0]);
    }

    [Fact]
    public void HitTestIndex_And_ApplyGap_WorkAsExpected()
    {
        var layout = BuiltinPresets.UltraWideThreeWay();
        Assert.Equal(0, RegionGeometry.HitTestIndex(layout, Monitor, 100, 500));
        Assert.Equal(1, RegionGeometry.HitTestIndex(layout, Monitor, 500, 500));
        Assert.Equal(2, RegionGeometry.HitTestIndex(layout, Monitor, 900, 500));

        var inset = RegionGeometry.ApplyGap(new RegionRect(0, 0, 500, 1000), 6);
        Assert.Equal(new RegionRect(6, 6, 488, 988), inset);
    }
}
