namespace Latch.Core.Config;

/// <summary>
/// Drag-to-snap binding: optional modifier chord + Drag.
/// <list type="bullet">
/// <item><description>Disabled: <see cref="DragSnapBinding.Enabled"/> false</description></item>
/// <item><description>Always on drag: enabled with <c>Modifiers == 0</c></description></item>
/// <item><description>Bind + Drag: enabled with one or more of Ctrl/Alt/Shift/Win</description></item>
/// </list>
/// </summary>
public readonly record struct DragSnapBinding(bool Enabled, int Modifiers)
{
    public static DragSnapBinding Default { get; } = new(true, HotkeyCatalog.ModShift);

    public int BaseModifiers =>
        Modifiers & (HotkeyCatalog.ModAlt | HotkeyCatalog.ModControl | HotkeyCatalog.ModShift | HotkeyCatalog.ModWin);

    public bool AlwaysOnDrag => Enabled && BaseModifiers == 0;

    public bool RequiresModifiers => Enabled && BaseModifiers != 0;
}

public static class DragSnapModes
{
    public const string Disabled = "disabled";
    public const string Drag = "drag";
    public const string ShiftDrag = "shiftDrag";

    public static DragSnapBinding Resolve(
        bool? enabled,
        int? modifiers,
        string? legacyMode,
        bool? legacyBool)
    {
        if (enabled is bool e)
        {
            var mods = modifiers is int m
                ? m & (HotkeyCatalog.ModAlt | HotkeyCatalog.ModControl | HotkeyCatalog.ModShift | HotkeyCatalog.ModWin)
                : HotkeyCatalog.ModShift;
            return new DragSnapBinding(e, mods);
        }

        if (!string.IsNullOrWhiteSpace(legacyMode))
        {
            return NormalizeMode(legacyMode) switch
            {
                Disabled => new DragSnapBinding(false, HotkeyCatalog.ModShift),
                Drag => new DragSnapBinding(true, 0),
                _ => new DragSnapBinding(true, HotkeyCatalog.ModShift),
            };
        }

        if (legacyBool is bool b)
        {
            return b
                ? new DragSnapBinding(true, HotkeyCatalog.ModShift)
                : new DragSnapBinding(false, HotkeyCatalog.ModShift);
        }

        if (modifiers is int onlyMods)
        {
            return new DragSnapBinding(
                true,
                onlyMods & (HotkeyCatalog.ModAlt | HotkeyCatalog.ModControl | HotkeyCatalog.ModShift | HotkeyCatalog.ModWin));
        }

        return DragSnapBinding.Default;
    }

    public static string NormalizeMode(string? mode) =>
        mode?.Trim().ToLowerInvariant() switch
        {
            "off" or "none" or "disabled" or "false" => Disabled,
            "always" or "drag" or "on" => Drag,
            "shift" or "shiftdrag" or "shift-drag" or "true" => ShiftDrag,
            _ => ShiftDrag,
        };

    public static bool IsModifierChordDown(int requiredBaseMods, Func<int, bool> isKeyDown)
    {
        requiredBaseMods &= HotkeyCatalog.ModAlt | HotkeyCatalog.ModControl | HotkeyCatalog.ModShift | HotkeyCatalog.ModWin;
        if (requiredBaseMods == 0)
        {
            return true;
        }

        if ((requiredBaseMods & HotkeyCatalog.ModControl) != 0
            && !(isKeyDown(0x11) || isKeyDown(0xA2) || isKeyDown(0xA3)))
        {
            return false;
        }

        if ((requiredBaseMods & HotkeyCatalog.ModShift) != 0
            && !(isKeyDown(0x10) || isKeyDown(0xA0) || isKeyDown(0xA1)))
        {
            return false;
        }

        if ((requiredBaseMods & HotkeyCatalog.ModAlt) != 0
            && !(isKeyDown(0x12) || isKeyDown(0xA4) || isKeyDown(0xA5)))
        {
            return false;
        }

        if ((requiredBaseMods & HotkeyCatalog.ModWin) != 0
            && !(isKeyDown(0x5B) || isKeyDown(0x5C)))
        {
            return false;
        }

        return true;
    }

    public static string[] ModifierLabels(int modifiers)
    {
        var parts = new List<string>(4);
        var baseMods = modifiers & (HotkeyCatalog.ModAlt | HotkeyCatalog.ModControl | HotkeyCatalog.ModShift | HotkeyCatalog.ModWin);
        if ((baseMods & HotkeyCatalog.ModControl) != 0) parts.Add("Ctrl");
        if ((baseMods & HotkeyCatalog.ModShift) != 0) parts.Add("Shift");
        if ((baseMods & HotkeyCatalog.ModAlt) != 0) parts.Add("Alt");
        if ((baseMods & HotkeyCatalog.ModWin) != 0) parts.Add("Win");
        return [.. parts];
    }

    public static string OverlayPrefix(DragSnapBinding binding)
    {
        if (!binding.Enabled)
        {
            return "Drag";
        }

        var labels = ModifierLabels(binding.BaseModifiers);
        return labels.Length == 0 ? "Drag" : $"{string.Join(" + ", labels)} + Drag";
    }
}
