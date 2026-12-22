using Latch.Core.Presets;
using Latch.Core.Regions;

namespace Latch.Core.Tests;

public class ZoneNavigationExpandTests
{
    private static readonly RegionRect Monitor = new(0, 0, 1000, 1000);

    [Fact]
    public void FindBestSeamNeighborIndex_TwoWayHorizontal()
    {
        var leaves = RegionGeometry.Flatten(BuiltinPresets.TwoWayHorizontal(), Monitor);
        Assert.Equal(1, ZoneNavigation.FindBestSeamNeighborIndex(leaves, 0));
        Assert.Equal(0, ZoneNavigation.FindBestSeamNeighborIndex(leaves, 1));
    }

    [Fact]
    public void Union_CombinesAdjacentLeaves()
    {
        var leaves = RegionGeometry.Flatten(BuiltinPresets.TwoWayHorizontal(), Monitor);
        var union = ZoneNavigation.Union(leaves[0], leaves[1]);
        Assert.Equal(0, union.X);
        Assert.Equal(0, union.Y);
        Assert.Equal(1000, union.Width);
        Assert.Equal(1000, union.Height);
    }

    [Fact]
    public void RegionRect_Intersects()
    {
        var a = new RegionRect(0, 0, 100, 100);
        var b = new RegionRect(50, 50, 100, 100);
        var c = new RegionRect(200, 200, 10, 10);
        Assert.True(a.Intersects(b));
        Assert.False(a.Intersects(c));
    }
}
