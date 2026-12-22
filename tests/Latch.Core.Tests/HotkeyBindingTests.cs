using Latch.Core.Config;

namespace Latch.Core.Tests;

public class HotkeyBindingTests
{
    [Fact]
    public void ConfigSerializer_RoundTripsShortcutBindings()
    {
        var config = new LatchConfig
        {
            Shortcuts = new Dictionary<string, HotkeyBindingDto>(StringComparer.OrdinalIgnoreCase)
            {
                ["snap"] = new HotkeyBindingDto
                {
                    Modifiers = HotkeyCatalog.DefaultModifiers,
                    VirtualKey = 0x53,
                },
                ["zone3"] = new HotkeyBindingDto
                {
                    Modifiers = HotkeyCatalog.ModAlt | HotkeyCatalog.ModWin | HotkeyCatalog.ModNoRepeat,
                    VirtualKey = 0x33,
                },
            },
        };

        var json = ConfigSerializer.Serialize(config);
        var loaded = ConfigSerializer.Deserialize(json);

        Assert.Equal(2, loaded.Shortcuts.Count);
        Assert.Equal(0x53, loaded.Shortcuts["snap"].VirtualKey);
        Assert.Equal(0x33, loaded.Shortcuts["zone3"].VirtualKey);
        Assert.Equal("Alt+Win+S", HotkeyCatalog.FormatDisplay(loaded.Shortcuts["snap"]));
    }

    [Fact]
    public void HotkeyCatalog_ResolveUsesDefaultsWhenUnset()
    {
        var binding = HotkeyCatalog.Resolve("highlight", null);
        Assert.Equal(0x48, binding.VirtualKey);
        Assert.Equal(HotkeyCatalog.DefaultModifiers, binding.Modifiers);
        Assert.Equal("Alt+Win+H", HotkeyCatalog.FormatDisplay(binding));
        Assert.True(HotkeyCatalog.IsDefaultBinding("highlight", binding));
    }

    [Fact]
    public void HotkeyCatalog_ResolvePreservesDisabledShortcut()
    {
        var shortcuts = new Dictionary<string, HotkeyBindingDto>(StringComparer.OrdinalIgnoreCase)
        {
            ["zone1"] = new HotkeyBindingDto { Modifiers = 0, VirtualKey = 0 },
        };

        var resolved = HotkeyCatalog.Resolve("zone1", shortcuts);
        Assert.Equal(0, resolved.VirtualKey);
        Assert.Equal("Disabled", HotkeyCatalog.FormatDisplay(resolved));
        Assert.Equal(["Disabled"], HotkeyCatalog.DisplayParts(resolved));
        Assert.False(HotkeyCatalog.IsDefaultBinding("zone1", resolved));
    }

    [Fact]
    public void HotkeyCatalog_FormatsFunctionAndNumpadKeys()
    {
        Assert.Equal("Ctrl+Shift+F1", HotkeyCatalog.FormatDisplay(HotkeyCatalog.ModControl | HotkeyCatalog.ModShift, 0x70));
        Assert.Equal("Alt+Num 5", HotkeyCatalog.FormatDisplay(HotkeyCatalog.ModAlt, 0x65));
        Assert.Equal("Ctrl+Alt+PgUp", HotkeyCatalog.FormatDisplay(HotkeyCatalog.ModControl | HotkeyCatalog.ModAlt, 0x21));
    }

    [Fact]
    public void HotkeyCatalog_UnpinActionDescribesUnlatchAndBorderlessPinStop()
    {
        var unpin = HotkeyCatalog.Find("unpin");
        Assert.NotNull(unpin);
        Assert.Equal("Unlatch window / stop borderless pin", unpin!.Label);
        Assert.Equal("Alt+Win+U", HotkeyCatalog.FormatDisplay(HotkeyCatalog.DefaultFor("unpin")));
    }

    [Fact]
    public void HotkeyCatalog_IncludesNewDailyDriverActions()
    {
        Assert.Equal("Shift+Alt+Win+C", HotkeyCatalog.FormatDisplay(HotkeyCatalog.DefaultFor("cyclePrevious")));
        Assert.Equal("Alt+Win+L", HotkeyCatalog.FormatDisplay(HotkeyCatalog.DefaultFor("showLatch")));
        Assert.Equal("Alt+Win+N", HotkeyCatalog.FormatDisplay(HotkeyCatalog.DefaultFor("center")));
        Assert.Equal("Alt+Win+T", HotkeyCatalog.FormatDisplay(HotkeyCatalog.DefaultFor("tileAll")));
        Assert.NotNull(HotkeyCatalog.Find("aspect"));
        Assert.True(HotkeyCatalog.Find("aspect")!.ShowInUi);
    }
}
