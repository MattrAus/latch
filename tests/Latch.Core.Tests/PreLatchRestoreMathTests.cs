using Latch.Core.Regions;

namespace Latch.Core.Tests;

public class PreLatchRestoreMathTests
{
    [Fact]
    public void IsDragMoveWithoutResize_DistinguishesTitlebarMoveFromBorderResizeAndTinyClick()
    {
        var start = new RegionRect(860, 0, 1720, 1400);

        // Titlebar drag move (same size, moved significantly)
        var moved = new RegionRect(620, 95, 1720, 1400);
        Assert.True(PreLatchRestoreMath.IsDragMoveWithoutResize(start, moved));
        Assert.False(PreLatchRestoreMath.DidSizeChangeDuringDrag(start, moved));

        // Accidental tiny click/nudge on titlebar (<= 10px movement)
        var nudged = new RegionRect(864, 3, 1720, 1400);
        Assert.False(PreLatchRestoreMath.IsDragMoveWithoutResize(start, nudged));
        Assert.False(PreLatchRestoreMath.DidSizeChangeDuringDrag(start, nudged));

        // Manual right-border resize (width changed, position stayed)
        var resizedRight = new RegionRect(860, 0, 1420, 1400);
        Assert.False(PreLatchRestoreMath.IsDragMoveWithoutResize(start, resizedRight));
        Assert.True(PreLatchRestoreMath.DidSizeChangeDuringDrag(start, resizedRight));

        // Manual left-border resize (both X and Width changed)
        var resizedLeft = new RegionRect(1020, 0, 1560, 1400);
        Assert.False(PreLatchRestoreMath.IsDragMoveWithoutResize(start, resizedLeft));
        Assert.True(PreLatchRestoreMath.DidSizeChangeDuringDrag(start, resizedLeft));
    }

    [Fact]
    public void IsDragMoveWithoutResize_AccountsForCrossMonitorDpiScaling()
    {
        var start96Dpi = new RegionRect(0, 0, 1280, 1400);
        // Dragged onto a 150% DPI monitor (1.5x pixel size without user border resize)
        var end144Dpi = new RegionRect(2800, 120, 1920, 2100);

        Assert.True(PreLatchRestoreMath.IsDragMoveWithoutResize(start96Dpi, end144Dpi, dpiScale: 1.5));
        Assert.False(PreLatchRestoreMath.DidSizeChangeDuringDrag(start96Dpi, end144Dpi, dpiScale: 1.5));
    }

    [Fact]
    public void ComputeDragUnlatchBounds_RestoresPreLatchSizeProportionallyAroundCursor()
    {
        var workArea = new RegionRect(0, 0, 3440, 1400);
        // Window was 1720x1400 and dragged to (700, 110); cursor sits 25% from its left edge (700 + 430 = 1130)
        var currentVisible = new RegionRect(700, 110, 1720, 1400);
        var preLatch = new RegionRect(200, 180, 1000, 720);

        var restored = PreLatchRestoreMath.ComputeDragUnlatchBounds(
            currentVisible,
            preLatch,
            cursorX: 1130,
            workArea);

        // 1130 - 0.25 * 1000 = 880; Top preserved at 110; size restored to 1000x720
        Assert.Equal(new RegionRect(880, 110, 1000, 720), restored);
    }

    [Fact]
    public void ComputeDragUnlatchBounds_ClampsToMonitorWorkAreaEdges()
    {
        var workArea = new RegionRect(0, 0, 2560, 1400);
        var preLatch = new RegionRect(300, 200, 1100, 800);

        // Dropped near far-left / above top edge
        var nearTopLeft = new RegionRect(-250, -30, 1720, 1400);
        var clampedLeft = PreLatchRestoreMath.ComputeDragUnlatchBounds(
            nearTopLeft,
            preLatch,
            cursorX: 40,
            workArea);

        Assert.Equal(0, clampedLeft.X);
        Assert.Equal(0, clampedLeft.Y);
        Assert.Equal(1100, clampedLeft.Width);
        Assert.Equal(800, clampedLeft.Height);

        // Dropped near far-right / near bottom taskbar
        var nearBottomRight = new RegionRect(1800, 1380, 1720, 1400);
        var clampedRight = PreLatchRestoreMath.ComputeDragUnlatchBounds(
            nearBottomRight,
            preLatch,
            cursorX: 2540,
            workArea);

        Assert.Equal(2560 - 1100, clampedRight.X);
        Assert.Equal(1400 - 64, clampedRight.Y);
        Assert.Equal(1100, clampedRight.Width);
        Assert.Equal(800, clampedRight.Height);
    }

    [Fact]
    public void ClampRestoredBoundsToArea_PreservesExactBoundsWhenInsideWorkArea()
    {
        var workArea = new RegionRect(0, 0, 3440, 1400);
        var original = new RegionRect(412, 168, 1240, 860);

        var restored = PreLatchRestoreMath.ClampRestoredBoundsToArea(original, workArea);
        Assert.Equal(original, restored);
    }

    [Fact]
    public void ClampRestoredBoundsToArea_BringsDisconnectedMonitorWindowBackOnScreen()
    {
        var primaryWorkArea = new RegionRect(0, 0, 1920, 1040);
        var disconnectedBounds = new RegionRect(3800, 150, 2200, 1200);

        var restored = PreLatchRestoreMath.ClampRestoredBoundsToArea(disconnectedBounds, primaryWorkArea);
        Assert.Equal(new RegionRect(0, 150, 1920, 1040), restored);
    }

    [Fact]
    public void ComputeFallbackRestoreBounds_CentersSeventyPercentOfWorkArea()
    {
        var workArea = new RegionRect(100, 40, 2000, 1000);
        var fallback = PreLatchRestoreMath.ComputeFallbackRestoreBounds(workArea);

        Assert.Equal(new RegionRect(400, 190, 1400, 700), fallback);
    }
}
