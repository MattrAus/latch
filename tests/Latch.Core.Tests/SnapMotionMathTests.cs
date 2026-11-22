using Latch.Core.Config;
using Latch.Core.Regions;

namespace Latch.Core.Tests;

public class SnapMotionMathTests
{
    [Fact]
    public void EasingCurves_RespectBoundariesAndMonotonicity()
    {
        Assert.Equal(0.0, SnapMotionMath.EaseOutCubic(-0.5));
        Assert.Equal(0.0, SnapMotionMath.EaseOutCubic(0.0));
        Assert.Equal(1.0, SnapMotionMath.EaseOutCubic(1.0));
        Assert.Equal(1.0, SnapMotionMath.EaseOutCubic(1.5));

        Assert.Equal(0.0, SnapMotionMath.EaseOutQuart(0.0));
        Assert.Equal(0.9375, SnapMotionMath.EaseOutQuart(0.5), precision: 6);
        Assert.Equal(1.0, SnapMotionMath.EaseOutQuart(1.0));
        Assert.Equal(1.0, SnapMotionMath.EaseOutQuart(double.NaN));

        Assert.Equal(0.0, SnapMotionMath.EaseOutQuint(0.0));
        Assert.Equal(1.0, SnapMotionMath.EaseOutQuint(1.0));

        var previous = 0.0;
        for (var step = 1; step <= 20; step++)
        {
            var t = step / 20.0;
            var eased = SnapMotionMath.EaseOutQuart(t);
            Assert.True(eased > previous);
            previous = eased;
        }
    }

    [Fact]
    public void NormalizeProgress_HandlesZeroNegativeAndNanDurations()
    {
        Assert.Equal(0.0, SnapMotionMath.NormalizeProgress(-10, 135));
        Assert.Equal(0.5, SnapMotionMath.NormalizeProgress(67.5, 135), precision: 6);
        Assert.Equal(1.0, SnapMotionMath.NormalizeProgress(200, 135));
        Assert.Equal(1.0, SnapMotionMath.NormalizeProgress(10, 0));
        Assert.Equal(1.0, SnapMotionMath.NormalizeProgress(10, -50));
        Assert.Equal(1.0, SnapMotionMath.NormalizeProgress(double.NaN, 135));
    }

    [Fact]
    public void InterpolateRect_HitsExactStartAndEndBounds()
    {
        var from = new RegionRect(120, 80, 900, 620);
        var to = new RegionRect(0, 0, 1280, 1400);

        Assert.Equal(from, SnapMotionMath.InterpolateRect(from, to, 0.0));
        Assert.Equal(from, SnapMotionMath.InterpolateRect(from, to, -0.25));
        Assert.Equal(to, SnapMotionMath.InterpolateRect(from, to, 1.0));
        Assert.Equal(to, SnapMotionMath.InterpolateRect(from, to, 1.4));
    }

    [Fact]
    public void InterpolateRect_And_ToPixelRect_KeepStationaryEdgesJitterFree()
    {
        // Window already touches right/bottom monitor edges (x=2560, y=1400) while expanding leftward/upward.
        var from = new RegionRect(1560, 400, 1000, 1000);
        var to = new RegionRect(1280, 0, 1280, 1400);

        for (var frame = 0; frame <= 24; frame++)
        {
            var t = frame / 24.0;
            var rect = SnapMotionMath.InterpolateRect(from, to, t);
            var pixel = SnapMotionMath.ToPixelRect(rect);

            Assert.Equal(2560, pixel.Right);
            Assert.Equal(1400, pixel.Bottom);
        }

        var finalPixel = SnapMotionMath.ToPixelRect(SnapMotionMath.InterpolateRect(from, to, 1.0));
        Assert.Equal(new PixelRect(1280, 0, 1280, 1400), finalPixel);
    }

    [Fact]
    public void ShouldAnimate_RejectsTinyDeltasInvalidSizesAndMinimizedCoords()
    {
        var target = new RegionRect(0, 0, 1280, 1400);

        Assert.False(SnapMotionMath.ShouldAnimate(new RegionRect(1, -1, 1280, 1399), target));
        Assert.False(SnapMotionMath.ShouldAnimate(new RegionRect(-32000, -32000, 160, 28), target));
        Assert.False(SnapMotionMath.ShouldAnimate(new RegionRect(0, 0, 0, 500), target));
        Assert.True(SnapMotionMath.ShouldAnimate(new RegionRect(40, 20, 1200, 1300), target));
    }

    [Fact]
    public void LatchConfig_DefaultsAndRoundTripsAnimateWindowSnap()
    {
        var defaults = new LatchConfig();
        Assert.True(defaults.General.AnimateWindowSnap);

        defaults.General.AnimateWindowSnap = false;
        var json = ConfigSerializer.Serialize(defaults);
        var reloaded = ConfigSerializer.Deserialize(json);
        Assert.False(reloaded.General.AnimateWindowSnap);
    }
}
