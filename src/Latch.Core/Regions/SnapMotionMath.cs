namespace Latch.Core.Regions;

/// <summary>
/// Integer pixel rectangle used when applying Win32 window geometry frames.
/// </summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;
}

/// <summary>
/// Pure easing and rectangle interpolation math for smooth window snapping.
/// </summary>
public static class SnapMotionMath
{
    /// <summary>
    /// Win32 coordinates at or below this threshold indicate an off-screen / minimized window (e.g. -32000).
    /// </summary>
    private const double OffScreenCoordinateThreshold = -16000.0;

    public static double Clamp01(double t)
    {
        if (double.IsNaN(t))
        {
            return 1.0;
        }

        return Math.Clamp(t, 0.0, 1.0);
    }

    public static double NormalizeProgress(double elapsedMs, double durationMs)
    {
        if (durationMs <= 0.0 || double.IsNaN(elapsedMs) || double.IsNaN(durationMs))
        {
            return 1.0;
        }

        return Clamp01(elapsedMs / durationMs);
    }

    /// <summary>
    /// Cubic ease-out: 1 - (1 - t)^3.
    /// </summary>
    public static double EaseOutCubic(double t)
    {
        var clamped = Clamp01(t);
        var inv = 1.0 - clamped;
        return 1.0 - (inv * inv * inv);
    }

    /// <summary>
    /// Quartic ease-out: 1 - (1 - t)^4. Fast initial launch with silky settle and zero overshoot.
    /// </summary>
    public static double EaseOutQuart(double t)
    {
        var clamped = Clamp01(t);
        var inv = 1.0 - clamped;
        var sq = inv * inv;
        return 1.0 - (sq * sq);
    }

    /// <summary>
    /// Quintic ease-out: 1 - (1 - t)^5.
    /// </summary>
    public static double EaseOutQuint(double t)
    {
        var clamped = Clamp01(t);
        var inv = 1.0 - clamped;
        var sq = inv * inv;
        return 1.0 - (sq * sq * inv);
    }

    public static double Lerp(double from, double to, double easedT) =>
        from + ((to - from) * easedT);

    /// <summary>
    /// Interpolates from <paramref name="from"/> to <paramref name="to"/> along a quartic ease-out curve.
    /// Interpolates opposite edges (Left/Top/Right/Bottom) so stationary edges remain locked.
    /// </summary>
    public static RegionRect InterpolateRect(RegionRect from, RegionRect to, double rawT)
    {
        if (double.IsNaN(rawT) || rawT >= 1.0)
        {
            return to;
        }

        if (rawT <= 0.0)
        {
            return from;
        }

        var eased = EaseOutQuart(rawT);
        var left = Lerp(from.X, to.X, eased);
        var top = Lerp(from.Y, to.Y, eased);
        var right = Lerp(from.Right, to.Right, eased);
        var bottom = Lerp(from.Bottom, to.Bottom, eased);

        return new RegionRect(
            left,
            top,
            Math.Max(1.0, right - left),
            Math.Max(1.0, bottom - top));
    }

    /// <summary>
    /// Rounds a floating-point rectangle by snapping its edges to integer pixels so stationary
    /// edges never jitter by ±1px during simultaneous move + resize frames.
    /// </summary>
    public static PixelRect ToPixelRect(RegionRect rect)
    {
        var left = (int)Math.Round(rect.X);
        var top = (int)Math.Round(rect.Y);
        var right = (int)Math.Round(rect.Right);
        var bottom = (int)Math.Round(rect.Bottom);

        return new PixelRect(
            left,
            top,
            Math.Max(1, right - left),
            Math.Max(1, bottom - top));
    }

    /// <summary>
    /// Determines whether <paramref name="from"/> and <paramref name="to"/> are valid on-screen bounds
    /// with enough delta to warrant smooth interpolation rather than an immediate placement.
    /// </summary>
    public static bool ShouldAnimate(RegionRect from, RegionRect to, double minDeltaPx = 2.0)
    {
        if (from.Width <= 0 || from.Height <= 0 || to.Width <= 0 || to.Height <= 0)
        {
            return false;
        }

        if (from.X <= OffScreenCoordinateThreshold || from.Y <= OffScreenCoordinateThreshold)
        {
            return false;
        }

        return Math.Abs(from.X - to.X) > minDeltaPx
               || Math.Abs(from.Y - to.Y) > minDeltaPx
               || Math.Abs(from.Width - to.Width) > minDeltaPx
               || Math.Abs(from.Height - to.Height) > minDeltaPx;
    }
}
