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

    [Fact]
    public void BuiltinPresets_All_HasFifteenUniqueNamedLayouts()
    {
        Assert.Equal(15, BuiltinPresets.All.Count);
        var names = BuiltinPresets.All.Select(p => p.Name).ToList();
        Assert.All(names, name => Assert.False(string.IsNullOrWhiteSpace(name)));
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        foreach (var name in names)
        {
            Assert.True(BuiltinPresets.IsBuiltinName(name));
            Assert.True(BuiltinPresets.IsBuiltinName(name!.ToUpperInvariant()));
        }

        Assert.False(BuiltinPresets.IsBuiltinName(null));
        Assert.False(BuiltinPresets.IsBuiltinName(""));
        Assert.False(BuiltinPresets.IsBuiltinName("Marvel Rivals + Discord"));
    }

    [Fact]
    public void FocusLeft_And_FocusRight_SplitTwoThirdsOnUltrawide()
    {
        var ultrawide = new RegionRect(0, 0, 5120, 1440);

        var left = RegionGeometry.Flatten(BuiltinPresets.FocusLeft(), ultrawide);
        Assert.Equal(2, left.Count);
        Assert.Equal(new RegionRect(0, 0, 3413, 1440), left[0]);
        Assert.Equal(new RegionRect(3413, 0, 1707, 1440), left[1]);
        AssertNoGapsOrOverlaps(left, ultrawide);

        var right = RegionGeometry.Flatten(BuiltinPresets.FocusRight(), ultrawide);
        Assert.Equal(2, right.Count);
        Assert.Equal(new RegionRect(0, 0, 1707, 1440), right[0]);
        Assert.Equal(new RegionRect(1707, 0, 3413, 1440), right[1]);
        AssertNoGapsOrOverlaps(right, ultrawide);
    }

    [Fact]
    public void ThreeColumns_AreEqualOnUltrawide()
    {
        var ultrawide = new RegionRect(0, 0, 5120, 1440);
        var leaves = RegionGeometry.Flatten(BuiltinPresets.ThreeColumns(), ultrawide);
        Assert.Equal(3, leaves.Count);
        Assert.Equal(new RegionRect(0, 0, 1707, 1440), leaves[0]);
        Assert.Equal(new RegionRect(1707, 0, 1706, 1440), leaves[1]);
        Assert.Equal(new RegionRect(3413, 0, 1707, 1440), leaves[2]);
        AssertNoGapsOrOverlaps(leaves, ultrawide);
    }

    [Fact]
    public void ThreeRows_AreEqualOnPortrait()
    {
        var portrait = new RegionRect(0, 0, 1440, 2560);
        var leaves = RegionGeometry.Flatten(BuiltinPresets.ThreeRows(), portrait);
        Assert.Equal(3, leaves.Count);
        Assert.Equal(new RegionRect(0, 0, 1440, 853), leaves[0]);
        Assert.Equal(new RegionRect(0, 853, 1440, 854), leaves[1]);
        Assert.Equal(new RegionRect(0, 1707, 1440, 853), leaves[2]);
        AssertNoGapsOrOverlaps(leaves, portrait);
    }

    [Fact]
    public void OneByOneByTwo_MirrorsTwoByOneByOne()
    {
        var ultrawide = new RegionRect(0, 0, 5120, 1440);
        var leaves = RegionGeometry.Flatten(BuiltinPresets.OneByOneByTwo(), ultrawide);
        Assert.Equal(3, leaves.Count);
        Assert.Equal(new RegionRect(0, 0, 1280, 1440), leaves[0]);
        Assert.Equal(new RegionRect(1280, 0, 1280, 1440), leaves[1]);
        Assert.Equal(new RegionRect(2560, 0, 2560, 1440), leaves[2]);
        AssertNoGapsOrOverlaps(leaves, ultrawide);
    }

    [Fact]
    public void FourColumns_AreEqualOnUltrawide()
    {
        var ultrawide = new RegionRect(0, 0, 5120, 1440);
        var leaves = RegionGeometry.Flatten(BuiltinPresets.FourColumns(), ultrawide);
        Assert.Equal(4, leaves.Count);
        Assert.All(leaves, leaf =>
        {
            Assert.Equal(1280, leaf.Width);
            Assert.Equal(1440, leaf.Height);
        });
        Assert.Equal(new RegionRect(0, 0, 1280, 1440), leaves[0]);
        Assert.Equal(new RegionRect(1280, 0, 1280, 1440), leaves[1]);
        Assert.Equal(new RegionRect(2560, 0, 1280, 1440), leaves[2]);
        Assert.Equal(new RegionRect(3840, 0, 1280, 1440), leaves[3]);
        AssertNoGapsOrOverlaps(leaves, ultrawide);
    }

    [Fact]
    public void CenterWithStackedSides_YieldsFiveZonesOnUltrawide()
    {
        var ultrawide = new RegionRect(0, 0, 5120, 1440);
        var leaves = RegionGeometry.Flatten(BuiltinPresets.CenterWithStackedSides(), ultrawide);
        Assert.Equal(5, leaves.Count);
        Assert.Equal(new RegionRect(0, 0, 1280, 720), leaves[0]);
        Assert.Equal(new RegionRect(0, 720, 1280, 720), leaves[1]);
        Assert.Equal(new RegionRect(1280, 0, 2560, 1440), leaves[2]);
        Assert.Equal(new RegionRect(3840, 0, 1280, 720), leaves[3]);
        Assert.Equal(new RegionRect(3840, 720, 1280, 720), leaves[4]);
        AssertNoGapsOrOverlaps(leaves, ultrawide);
    }

    [Fact]
    public void SixGrid_YieldsTwoRowsOfThreeOnStandard()
    {
        var monitor = new RegionRect(0, 0, 2560, 1440);
        var leaves = RegionGeometry.Flatten(BuiltinPresets.SixGrid(), monitor);
        Assert.Equal(6, leaves.Count);

        // Top row: 1, 2, 3
        Assert.Equal(new RegionRect(0, 0, 853, 720), leaves[0]);
        Assert.Equal(new RegionRect(853, 0, 854, 720), leaves[1]);
        Assert.Equal(new RegionRect(1707, 0, 853, 720), leaves[2]);
        // Bottom row: 4, 5, 6
        Assert.Equal(new RegionRect(0, 720, 853, 720), leaves[3]);
        Assert.Equal(new RegionRect(853, 720, 854, 720), leaves[4]);
        Assert.Equal(new RegionRect(1707, 720, 853, 720), leaves[5]);
        AssertNoGapsOrOverlaps(leaves, monitor);
    }

    private static void AssertNoGapsOrOverlaps(IReadOnlyList<RegionRect> leaves, RegionRect bounds)
    {
        var area = leaves.Sum(l => l.Width * l.Height);
        Assert.Equal(bounds.Width * bounds.Height, area, precision: 0);

        for (var i = 0; i < leaves.Count; i++)
        {
            Assert.True(leaves[i].X >= bounds.X);
            Assert.True(leaves[i].Y >= bounds.Y);
            Assert.True(leaves[i].Right <= bounds.Right + 0.01);
            Assert.True(leaves[i].Bottom <= bounds.Bottom + 0.01);
        }
    }
}
