using Latch.Core.Layout;
using Latch.Core.Presets;
using Latch.Core.Regions;

namespace Latch.Core.Tests;

public class DisplayTopologyTests
{
    [Fact]
    public void Diff_DetectsUnplugResizeAndAdd()
    {
        var before = new[]
        {
            Snap("\\\\.\\DISPLAY1", 0, 0, 5120, 1440, primary: true),
            Snap("\\\\.\\DISPLAY2", 5120, 0, 1920, 1080, primary: false),
        };
        var after = new[]
        {
            Snap("\\\\.\\DISPLAY1", 0, 0, 3840, 1080, primary: true),
            Snap("\\\\.\\DISPLAY3", 3840, 0, 1920, 1080, primary: false),
        };

        var change = DisplayTopology.Diff(before, after);

        Assert.Equal(["\\\\.\\DISPLAY2"], change.RemovedKeys);
        Assert.Equal(["\\\\.\\DISPLAY3"], change.AddedKeys);
        Assert.Equal(["\\\\.\\DISPLAY1"], change.ResizedKeys);
        Assert.True(change.HasChanges);
    }

    [Fact]
    public void Diff_UnchangedArrangement_HasNoChanges()
    {
        var monitors = new[]
        {
            Snap("\\\\.\\DISPLAY1", 0, 0, 1920, 1080, primary: true),
            Snap("\\\\.\\DISPLAY2", 1920, 0, 1920, 1080, primary: false),
        };

        var change = DisplayTopology.Diff(monitors, monitors);

        Assert.False(change.HasChanges);
        Assert.Empty(change.RemovedKeys);
        Assert.Empty(change.AddedKeys);
        Assert.Empty(change.ResizedKeys);
    }

    [Fact]
    public void AfterUnplug_RemainingNeighborStillAdjacent()
    {
        var before = new[]
        {
            new RegionRect(0, 0, 1920, 1080),
            new RegionRect(1920, 0, 1920, 1080),
            new RegionRect(3840, 0, 1920, 1080),
        };
        var after = new[]
        {
            before[0],
            before[2] with { X = 1920 },
        };

        Assert.Equal(1, MonitorArrangement.FindAdjacentIndex(before, 0, ZoneNavDirection.Right));
        Assert.Equal(1, MonitorArrangement.FindAdjacentIndex(after, 0, ZoneNavDirection.Right));
        Assert.Equal(-1, MonitorArrangement.FindAdjacentIndex(after, 1, ZoneNavDirection.Right));
    }

    [Fact]
    public void SameLayout_ReflowsWhenWorkAreaChanges()
    {
        var layout = BuiltinPresets.TwoWayHorizontal();
        var before = RegionGeometry.Flatten(layout, new RegionRect(0, 0, 5120, 1400));
        var after = RegionGeometry.Flatten(layout, new RegionRect(0, 0, 3840, 1040));

        Assert.Equal(2, before.Count);
        Assert.Equal(2560, before[0].Width);
        Assert.Equal(1920, after[0].Width);
        Assert.Equal(1040, after[0].Height);
        Assert.Equal(after[0].Right, after[1].X);
    }

    [Fact]
    public void LayoutSession_DropsDisconnectedMonitorState()
    {
        var session = new LayoutSession();
        session.SetActive("\\\\.\\DISPLAY1", BuiltinPresets.Quarters());
        session.SetActive("\\\\.\\DISPLAY2", BuiltinPresets.ThreeColumns());
        session.CyclePresets("\\\\.\\DISPLAY2");

        session.DropInactiveMonitors(["\\\\.\\DISPLAY1"]);

        Assert.Equal("Quarters", session.GetActive("\\\\.\\DISPLAY1").Name);
        Assert.Equal(BuiltinPresets.TwoWayHorizontal().Name, session.GetActive("\\\\.\\DISPLAY2").Name);
    }

    private static MonitorSnapshot Snap(
        string key,
        double x,
        double y,
        double width,
        double height,
        bool primary) =>
        new(key, new RegionRect(x, y, width, height), new RegionRect(x, y, width, height - 40), primary);
}
