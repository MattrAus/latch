namespace Latch.Core.Regions;

/// <summary>
/// Pure geometry calculations for restoring pre-latch window dimensions and positions
/// when unlatching via drag-out, shortcut, tray, or UI action.
/// </summary>
public static class PreLatchRestoreMath
{
    private const double MinVisibleTitlebarSlicePx = 64.0;

    /// <summary>
    /// Returns true when a completed Win32 MoveSize loop moved the window horizontally/vertically
    /// without manually resizing its borders (accounting for any cross-monitor DPI scale factor).
    /// </summary>
    public static bool IsDragMoveWithoutResize(
        RegionRect dragStartBounds,
        RegionRect dragEndBounds,
        double dpiScale = 1.0,
        double sizeTolerancePx = 8.0,
        double minMoveDeltaPx = 10.0)
    {
        if (dragStartBounds.Width <= 0
            || dragStartBounds.Height <= 0
            || dragEndBounds.Width <= 0
            || dragEndBounds.Height <= 0)
        {
            return false;
        }

        if (DidSizeChangeDuringDrag(dragStartBounds, dragEndBounds, dpiScale, sizeTolerancePx))
        {
            return false;
        }

        var dx = Math.Abs(dragEndBounds.X - dragStartBounds.X);
        var dy = Math.Abs(dragEndBounds.Y - dragStartBounds.Y);
        return dx > minMoveDeltaPx || dy > minMoveDeltaPx;
    }

    /// <summary>
    /// Returns true when the user manually resized one or more window edges during a MoveSize loop.
    /// </summary>
    public static bool DidSizeChangeDuringDrag(
        RegionRect dragStartBounds,
        RegionRect dragEndBounds,
        double dpiScale = 1.0,
        double sizeTolerancePx = 8.0)
    {
        if (dragStartBounds.Width <= 0
            || dragStartBounds.Height <= 0
            || dragEndBounds.Width <= 0
            || dragEndBounds.Height <= 0)
        {
            return false;
        }

        var safeScale = SanitizeScale(dpiScale);
        var expectedWidth = dragStartBounds.Width * safeScale;
        var expectedHeight = dragStartBounds.Height * safeScale;
        var effectiveTolerance = safeScale == 1.0 ? sizeTolerancePx : Math.Max(sizeTolerancePx, 16.0);

        return Math.Abs(dragEndBounds.Width - expectedWidth) > effectiveTolerance
               || Math.Abs(dragEndBounds.Height - expectedHeight) > effectiveTolerance;
    }

    /// <summary>
    /// Restores <paramref name="preLatchBounds"/> width/height while keeping the window anchored
    /// proportionally around <paramref name="cursorX"/> at the dropped vertical position
    /// <paramref name="currentVisible"/>.Y, clamped sensibly within <paramref name="workArea"/>.
    /// </summary>
    public static RegionRect ComputeDragUnlatchBounds(
        RegionRect currentVisible,
        RegionRect preLatchBounds,
        double cursorX,
        RegionRect workArea,
        double dpiScale = 1.0)
    {
        var safeScale = SanitizeScale(dpiScale);
        var width = Math.Max(1.0, Math.Round(preLatchBounds.Width * safeScale));
        var height = Math.Max(1.0, Math.Round(preLatchBounds.Height * safeScale));

        if (workArea.Width > 0 && width > workArea.Width)
        {
            width = workArea.Width;
        }

        if (workArea.Height > 0 && height > workArea.Height)
        {
            height = workArea.Height;
        }

        var ratioX = currentVisible.Width > 0 && !double.IsNaN(cursorX) && !double.IsInfinity(cursorX)
            ? Math.Clamp((cursorX - currentVisible.X) / currentVisible.Width, 0.0, 1.0)
            : 0.5;

        var anchorX = !double.IsNaN(cursorX) && !double.IsInfinity(cursorX)
            ? cursorX
            : currentVisible.X + (currentVisible.Width * 0.5);

        var left = Math.Round(anchorX - (ratioX * width));
        var top = Math.Round(currentVisible.Y);

        return ClampPositionToArea(new RegionRect(left, top, width, height), workArea);
    }

    /// <summary>
    /// Clamps a saved <paramref name="preLatchBounds"/> so it stays accessible within <paramref name="area"/>
    /// (preserving exact pixel coordinates whenever already inside <paramref name="area"/>).
    /// </summary>
    public static RegionRect ClampRestoredBoundsToArea(RegionRect preLatchBounds, RegionRect area)
    {
        var width = Math.Max(1.0, Math.Round(preLatchBounds.Width));
        var height = Math.Max(1.0, Math.Round(preLatchBounds.Height));

        if (area.Width > 0 && width > area.Width)
        {
            width = area.Width;
        }

        if (area.Height > 0 && height > area.Height)
        {
            height = area.Height;
        }

        var candidate = new RegionRect(
            Math.Round(preLatchBounds.X),
            Math.Round(preLatchBounds.Y),
            width,
            height);

        return ClampPositionToArea(candidate, area);
    }

    /// <summary>
    /// Computes a centered 70% work-area rectangle when unlatching a window whose pre-latch bounds
    /// were not previously observed (e.g. snapped before Latch launched).
    /// </summary>
    public static RegionRect ComputeFallbackRestoreBounds(RegionRect workArea, double scale = 0.70)
    {
        if (workArea.Width <= 0 || workArea.Height <= 0)
        {
            return new RegionRect(120, 80, 1120, 720);
        }

        var clampedScale = double.IsNaN(scale) || double.IsInfinity(scale)
            ? 0.70
            : Math.Clamp(scale, 0.25, 0.95);

        var width = Math.Max(1.0, Math.Round(workArea.Width * clampedScale));
        var height = Math.Max(1.0, Math.Round(workArea.Height * clampedScale));
        var left = workArea.X + Math.Round((workArea.Width - width) / 2.0);
        var top = workArea.Y + Math.Round((workArea.Height - height) / 2.0);

        return new RegionRect(left, top, width, height);
    }

    private static RegionRect ClampPositionToArea(RegionRect rect, RegionRect area)
    {
        if (area.Width <= 0 || area.Height <= 0)
        {
            return rect;
        }

        var maxLeft = Math.Max(area.X, area.Right - rect.Width);
        var left = Math.Clamp(rect.X, area.X, maxLeft);

        var minVisibleSlice = Math.Min(rect.Height, MinVisibleTitlebarSlicePx);
        var maxTop = Math.Max(area.Y, area.Bottom - minVisibleSlice);
        var top = Math.Clamp(rect.Y, area.Y, maxTop);

        return new RegionRect(left, top, rect.Width, rect.Height);
    }

    private static double SanitizeScale(double scale) =>
        double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0.0 ? 1.0 : scale;
}
