using Latch.Core.Presets;
using Latch.Core.Regions;

namespace Latch.Core.Tests;

public class ZoneSeamSpanTests
{
    private static readonly RegionRect Monitor = new(0, 0, 1000, 1000);

    [Fact]
    public void TwoWayHorizontal_VerticalSeamSpansBoth()
    {
        var leaves = RegionGeometry.Flatten(BuiltinPresets.TwoWayHorizontal(), Monitor);
        Assert.True(
            ZoneSeamSpan.TryFindSpanAtPoint(leaves, 500, 500, out var a, out var b, out var union));
        Assert.Equal(0, a);
        Assert.Equal(1, b);
        Assert.Equal(new RegionRect(0, 0, 1000, 1000), union);
    }

    [Fact]
    public void TwoWayVertical_HorizontalSeamSpansBoth()
    {
        var leaves = RegionGeometry.Flatten(BuiltinPresets.TwoWayVertical(), Monitor);
        Assert.True(
            ZoneSeamSpan.TryFindSpanAtPoint(leaves, 500, 500, out var a, out var b, out var union));
        Assert.Equal(0, a);
        Assert.Equal(1, b);
        Assert.Equal(new RegionRect(0, 0, 1000, 1000), union);
    }

    [Fact]
    public void TwoOnTheRight_FullHeightAndHalfDoNotSpan()
    {
        // Zone 0 = full-height left (750×1000); 1/2 = stacked right (250×500 each).
        var leaves = RegionGeometry.Flatten(BuiltinPresets.TwoOnTheRight(), Monitor);
        Assert.Equal(3, leaves.Count);

        // Cursor on the vertical seam between full-height left and top-right half —
        // tops/bottoms are NOT aligned → no span.
        Assert.False(
            ZoneSeamSpan.TryFindSpanAtPoint(leaves, 750, 250, out _, out _, out _));

        // Horizontal seam between the two right halves DOES span (same left/right).
        Assert.True(
            ZoneSeamSpan.TryFindSpanAtPoint(leaves, 875, 500, out var a, out var b, out var union));
        Assert.True((a == 1 && b == 2) || (a == 2 && b == 1));
        Assert.Equal(new RegionRect(750, 0, 250, 1000), union);
    }

    [Fact]
    public void Quarters_InteriorCrossDoesNotSpanMismatchedHorizons()
    {
        var leaves = RegionGeometry.Flatten(BuiltinPresets.Quarters(), Monitor);
        // Dead center where four zones meet — no single same-horizon pair uniquely under cursor
        // with a clean two-zone span along one seam. Point on left column's horizontal seam:
        Assert.True(
            ZoneSeamSpan.TryFindSpanAtPoint(leaves, 250, 500, out var a, out var b, out var union));
        Assert.True((a == 0 && b == 1) || (a == 1 && b == 0));
        Assert.Equal(new RegionRect(0, 0, 500, 1000), union);

        // Vertical seam across top row (same top/bottom for top-left and top-right):
        Assert.True(
            ZoneSeamSpan.TryFindSpanAtPoint(leaves, 500, 250, out a, out b, out union));
        Assert.True((a == 0 && b == 2) || (a == 2 && b == 0));
        Assert.Equal(new RegionRect(0, 0, 1000, 500), union);
    }

    [Fact]
    public void SharesVerticalSeam_RejectsMismatchedHeights()
    {
        var full = new RegionRect(0, 0, 500, 1000);
        var half = new RegionRect(500, 0, 500, 500);
        Assert.False(ZoneSeamSpan.SharesVerticalSeamSameHorizon(full, half));
    }
}
