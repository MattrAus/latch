using Latch.Core.Config;

namespace Latch.Core.Tests;

public class DragSnapModesTests
{
    [Fact]
    public void Resolve_PrefersExplicitEnabledAndModifiers()
    {
        var disabled = DragSnapModes.Resolve(enabled: false, modifiers: HotkeyCatalog.ModControl, legacyMode: null, legacyBool: null);
        Assert.False(disabled.Enabled);
        Assert.Equal(HotkeyCatalog.ModControl, disabled.BaseModifiers);

        var plainDrag = DragSnapModes.Resolve(enabled: true, modifiers: 0, legacyMode: null, legacyBool: null);
        Assert.True(plainDrag.Enabled);
        Assert.True(plainDrag.AlwaysOnDrag);

        var chord = DragSnapModes.Resolve(enabled: true, modifiers: HotkeyCatalog.ModAlt | HotkeyCatalog.ModShift, legacyMode: null, legacyBool: null);
        Assert.True(chord.RequiresModifiers);
        Assert.Equal(HotkeyCatalog.ModAlt | HotkeyCatalog.ModShift, chord.BaseModifiers);
    }

    [Theory]
    [InlineData(null, null, true, HotkeyCatalog.ModShift)]
    [InlineData("drag", null, true, 0)]
    [InlineData("disabled", null, false, HotkeyCatalog.ModShift)]
    [InlineData(null, true, true, HotkeyCatalog.ModShift)]
    [InlineData(null, false, false, HotkeyCatalog.ModShift)]
    [InlineData("drag", false, true, 0)]
    public void Resolve_FallsBackToLegacyModeThenBool(
        string? mode,
        bool? legacy,
        bool expectedEnabled,
        int expectedModifiers)
    {
        var binding = DragSnapModes.Resolve(
            enabled: null,
            modifiers: null,
            legacyMode: mode,
            legacyBool: legacy);
        Assert.Equal(expectedEnabled, binding.Enabled);
        Assert.Equal(expectedModifiers, binding.BaseModifiers);
    }

    [Fact]
    public void OverlayPrefix_ReflectsBinding()
    {
        Assert.Equal("Drag", DragSnapModes.OverlayPrefix(new DragSnapBinding(false, HotkeyCatalog.ModShift)));
        Assert.Equal("Drag", DragSnapModes.OverlayPrefix(new DragSnapBinding(true, 0)));
        Assert.Equal("Shift + Drag", DragSnapModes.OverlayPrefix(new DragSnapBinding(true, HotkeyCatalog.ModShift)));
        Assert.Equal(
            "Ctrl + Alt + Drag",
            DragSnapModes.OverlayPrefix(new DragSnapBinding(true, HotkeyCatalog.ModControl | HotkeyCatalog.ModAlt)));
    }

    [Fact]
    public void IsModifierChordDown_RequiresAllConfiguredModifiers()
    {
        static bool OnlyShift(int vk) =>
            vk is 0x10 or 0xA0 or 0xA1;

        Assert.True(DragSnapModes.IsModifierChordDown(0, _ => false));
        Assert.True(DragSnapModes.IsModifierChordDown(HotkeyCatalog.ModShift, OnlyShift));
        Assert.False(DragSnapModes.IsModifierChordDown(HotkeyCatalog.ModControl | HotkeyCatalog.ModShift, OnlyShift));
    }
}
