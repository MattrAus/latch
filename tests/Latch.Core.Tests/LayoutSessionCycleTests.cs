using Latch.Core.Layout;
using Latch.Core.Presets;

namespace Latch.Core.Tests;

public class LayoutSessionCycleTests
{
    [Fact]
    public void CyclePresets_ForwardAndReverse()
    {
        var session = new LayoutSession();
        var first = session.CyclePresets("mon", direction: 1);
        var second = session.CyclePresets("mon", direction: 1);
        Assert.NotEqual(first.Name, second.Name);

        var back = session.CyclePresets("mon", direction: -1);
        Assert.Equal(first.Name, back.Name);
    }

    [Fact]
    public void ApplyPresetByIndex_SelectsBuiltin()
    {
        var session = new LayoutSession();
        var builtins = BuiltinPresets.All.ToList();
        Assert.True(builtins.Count >= 2);

        var layout = session.ApplyPresetByIndex("mon", 1);
        Assert.NotNull(layout);
        Assert.Equal(builtins[1].Name, layout!.Name);
        Assert.Null(session.ApplyPresetByIndex("mon", 999));
    }
}
