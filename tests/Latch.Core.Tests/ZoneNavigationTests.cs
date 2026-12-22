using Latch.Core.Presets;
using Latch.Core.Regions;

namespace Latch.Core.Tests;

public class ZoneNavigationTests
{
    private static readonly RegionRect Monitor = new(0, 0, 1000, 1000);

    [Fact]
    public void TwoWayHorizontal_LeftRightNeighbors()
    {
        var leaves = RegionGeometry.Flatten(BuiltinPresets.TwoWayHorizontal(), Monitor);
        Assert.Equal(1, ZoneNavigation.FindNeighborIndex(leaves, 0, ZoneNavDirection.Right));
        Assert.Equal(0, ZoneNavigation.FindNeighborIndex(leaves, 1, ZoneNavDirection.Left));
        Assert.Equal(-1, ZoneNavigation.FindNeighborIndex(leaves, 0, ZoneNavDirection.Left));
        Assert.Equal(-1, ZoneNavigation.FindNeighborIndex(leaves, 0, ZoneNavDirection.Up));
    }

    [Fact]
    public void TwoWayVertical_UpDownNeighbors()
    {
        var leaves = RegionGeometry.Flatten(BuiltinPresets.TwoWayVertical(), Monitor);
        Assert.Equal(1, ZoneNavigation.FindNeighborIndex(leaves, 0, ZoneNavDirection.Down));
        Assert.Equal(0, ZoneNavigation.FindNeighborIndex(leaves, 1, ZoneNavDirection.Up));
        Assert.Equal(-1, ZoneNavigation.FindNeighborIndex(leaves, 0, ZoneNavDirection.Right));
    }

    [Fact]
    public void Quarters_NavigatesCardinalDirections()
    {
        // Flatten order for Quarters: left-top, left-bottom, right-top, right-bottom
        var leaves = RegionGeometry.Flatten(BuiltinPresets.Quarters(), Monitor);
        Assert.Equal(4, leaves.Count);

        Assert.Equal(2, ZoneNavigation.FindNeighborIndex(leaves, 0, ZoneNavDirection.Right));
        Assert.Equal(1, ZoneNavigation.FindNeighborIndex(leaves, 0, ZoneNavDirection.Down));
        Assert.Equal(0, ZoneNavigation.FindNeighborIndex(leaves, 2, ZoneNavDirection.Left));
        Assert.Equal(3, ZoneNavigation.FindNeighborIndex(leaves, 2, ZoneNavDirection.Down));
        Assert.Equal(2, ZoneNavigation.FindNeighborIndex(leaves, 3, ZoneNavDirection.Up));
        Assert.Equal(-1, ZoneNavigation.FindNeighborIndex(leaves, 0, ZoneNavDirection.Up));
    }

    [Fact]
    public void TwoOnTheRight_DoesNotJumpToNonOverlappingHalf()
    {
        // Zone 0 = full-height left; zones 1/2 = stacked right half.
        var leaves = RegionGeometry.Flatten(BuiltinPresets.TwoOnTheRight(), Monitor);
        Assert.Equal(3, leaves.Count);

        // From left full-height, Right should pick the nearer vertically-overlapping right zone
        // (both overlap; closest center wins — top-right is closer to vertical center of left? 
        // left center Y=500; top-right cy=250; bottom-right cy=750 → top is equally distant as bottom...
        // Math.Abs(500-250)=250, Math.Abs(500-750)=250 — either is fine; must be 1 or 2.
        var right = ZoneNavigation.FindNeighborIndex(leaves, 0, ZoneNavDirection.Right);
        Assert.True(right is 1 or 2);

        // From top-right, Down goes to bottom-right — not left full-height via Down.
        Assert.Equal(2, ZoneNavigation.FindNeighborIndex(leaves, 1, ZoneNavDirection.Down));
        Assert.Equal(0, ZoneNavigation.FindNeighborIndex(leaves, 1, ZoneNavDirection.Left));
    }

    [Fact]
    public void IndexContainingPoint_FindsLeaf()
    {
        var leaves = RegionGeometry.Flatten(BuiltinPresets.TwoWayHorizontal(), Monitor);
        Assert.Equal(0, ZoneNavigation.IndexContainingPoint(leaves, 100, 100));
        Assert.Equal(1, ZoneNavigation.IndexContainingPoint(leaves, 750, 100));
        Assert.Equal(-1, ZoneNavigation.IndexContainingPoint(leaves, -10, 0));
    }

    [Fact]
    public void FindEntryIndex_LandsOnOverlappingZoneOfTheNextMonitor()
    {
        var left = RegionGeometry.Flatten(BuiltinPresets.TwoWayHorizontal(), new RegionRect(0, 0, 2000, 1000));
        var right = RegionGeometry.Flatten(BuiltinPresets.TwoWayHorizontal(), new RegionRect(2000, 0, 2000, 1000));

        // Leaving the right half of the left monitor should enter the left half of the right monitor.
        Assert.Equal(0, ZoneNavigation.FindEntryIndex(left[1], right, ZoneNavDirection.Right));
        Assert.Equal(1, ZoneNavigation.FindEntryIndex(right[0], left, ZoneNavDirection.Left));
    }

    [Fact]
    public void FindEntryIndex_PrefersTheVerticallyOverlappingHalf()
    {
        var source = new RegionRect(0, 0, 1000, 500);
        var target = RegionGeometry.Flatten(BuiltinPresets.TwoWayVertical(), new RegionRect(1000, 0, 1000, 1000));

        Assert.Equal(0, ZoneNavigation.FindEntryIndex(source, target, ZoneNavDirection.Right));
    }
}
