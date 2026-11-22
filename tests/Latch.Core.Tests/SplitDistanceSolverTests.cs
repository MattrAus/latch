using Latch.Core.Aspect;
using Latch.Core.Regions;

namespace Latch.Core.Tests;

public class SplitDistanceSolverTests
{
    [Fact]
    public void DistanceForFirstPane_Horizontal_Makes16x9Column()
    {
        // Ultrawide 3440x1440 work area — 16:9 column width = 1440 * 16/9 = 2560 → distance = 2560/3440
        var parent = new RegionRect(0, 0, 3440, 1440);
        var d = SplitDistanceSolver.DistanceForFirstPane(
            parent,
            SplitOrientation.Horizontal,
            new AspectRatio(16, 9, "16:9"));

        Assert.NotNull(d);
        Assert.Equal(2560.0 / 3440.0, d.Value, precision: 6);

        var leaves = RegionGeometry.Flatten(
            RegionLayout.FromSplit(null, SplitNode.LeafSplit(SplitOrientation.Horizontal, d.Value)),
            parent);
        Assert.Equal(16.0 / 9.0, leaves[0].Width / leaves[0].Height, precision: 5);
    }

    [Fact]
    public void SnapDistance_SnapsNear16x9()
    {
        var parent = new RegionRect(0, 0, 3440, 1440);
        var exact = SplitDistanceSolver.DistanceForFirstPane(
            parent,
            SplitOrientation.Horizontal,
            new AspectRatio(16, 9, "16:9"))!.Value;

        var snapped = SplitDistanceSolver.SnapDistance(
            parent,
            SplitOrientation.Horizontal,
            exact - 0.01);

        Assert.True(snapped.Snapped);
        Assert.Equal(exact, snapped.Distance, precision: 6);
        Assert.Equal("16:9", snapped.MatchedRatio!.Value.Name);
    }

    [Fact]
    public void EqualSplits_ThreeColumns_AreEven()
    {
        var layout = SplitDistanceSolver.EqualSplits(SplitOrientation.Horizontal, 3);
        var leaves = RegionGeometry.Flatten(layout, new RegionRect(0, 0, 3000, 1000));
        Assert.Equal(3, leaves.Count);
        Assert.All(leaves, l => Assert.Equal(1000, l.Width, precision: 5));
    }

    [Fact]
    public void BestEqualColumns_Ultrawide_PrefersTwoSixteenByNine()
    {
        // 5120x1440 → two 2560x1440 panes are exact 16:9
        var layout = SplitDistanceSolver.BestEqualColumns(new RegionRect(0, 0, 5120, 1440));
        var leaves = RegionGeometry.Flatten(layout, new RegionRect(0, 0, 5120, 1440));
        Assert.Equal(2, leaves.Count);
        Assert.Equal(16.0 / 9.0, leaves[0].Width / leaves[0].Height, precision: 3);
    }
}
