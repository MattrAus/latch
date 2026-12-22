using Latch.Core.Regions;

namespace Latch.Core.Tests;

public class MonitorArrangementTests
{
    [Fact]
    public void SideBySide_RightAndLeftAreAdjacent()
    {
        var bounds = new RegionRect[]
        {
            new(0, 0, 5120, 1440),
            new(5120, 0, 1920, 1080),
        };

        Assert.Equal(1, MonitorArrangement.FindAdjacentIndex(bounds, 0, ZoneNavDirection.Right));
        Assert.Equal(0, MonitorArrangement.FindAdjacentIndex(bounds, 1, ZoneNavDirection.Left));
        Assert.Equal(-1, MonitorArrangement.FindAdjacentIndex(bounds, 0, ZoneNavDirection.Left));
        Assert.Equal(-1, MonitorArrangement.FindAdjacentIndex(bounds, 0, ZoneNavDirection.Up));
    }

    [Fact]
    public void ThreeAcross_PicksTheNearestNotTheFarOne()
    {
        var bounds = new RegionRect[]
        {
            new(0, 0, 1920, 1080),
            new(1920, 0, 1920, 1080),
            new(3840, 0, 1920, 1080),
        };

        Assert.Equal(1, MonitorArrangement.FindAdjacentIndex(bounds, 0, ZoneNavDirection.Right));
        Assert.Equal(2, MonitorArrangement.FindAdjacentIndex(bounds, 1, ZoneNavDirection.Right));
        Assert.Equal(1, MonitorArrangement.FindAdjacentIndex(bounds, 2, ZoneNavDirection.Left));
    }

    [Fact]
    public void Stacked_UpAndDownAreAdjacent()
    {
        var bounds = new RegionRect[]
        {
            new(0, 0, 1920, 1080),
            new(0, 1080, 1920, 1080),
        };

        Assert.Equal(1, MonitorArrangement.FindAdjacentIndex(bounds, 0, ZoneNavDirection.Down));
        Assert.Equal(0, MonitorArrangement.FindAdjacentIndex(bounds, 1, ZoneNavDirection.Up));
        Assert.Equal(-1, MonitorArrangement.FindAdjacentIndex(bounds, 0, ZoneNavDirection.Right));
    }

    [Fact]
    public void DiagonalOnly_IsNotAdjacent()
    {
        var bounds = new RegionRect[]
        {
            new(0, 0, 1920, 1080),
            new(1920, 1080, 1920, 1080),
        };

        Assert.Equal(-1, MonitorArrangement.FindAdjacentIndex(bounds, 0, ZoneNavDirection.Right));
        Assert.Equal(-1, MonitorArrangement.FindAdjacentIndex(bounds, 0, ZoneNavDirection.Down));
    }
}