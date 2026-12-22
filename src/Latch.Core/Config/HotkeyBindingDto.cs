namespace Latch.Core.Config;

public sealed class HotkeyBindingDto
{
    public int Modifiers { get; set; }

    public int VirtualKey { get; set; }
}

public static class HotkeyCatalog
{
    public const int ModAlt = 0x0001;
    public const int ModControl = 0x0002;
    public const int ModShift = 0x0004;
    public const int ModWin = 0x0008;
    public const int ModNoRepeat = 0x4000;

    public const int DefaultModifiers = ModAlt | ModWin | ModNoRepeat;

    public sealed record ActionDef(
        string Id,
        int HotkeyId,
        int DefaultVirtualKey,
        string Label,
        string Group,
        bool ShowInUi = true,
        int? DefaultModifiersOverride = null);

    private static readonly ActionDef[] AllActions =
    [
        new("snap", 3, 0x53, "Snap active window to zone under cursor", "snap"),
        new("highlight", 1, 0x48, "Flash numbered zones on screen", "layouts"),
        new("cycle", 2, 0x43, "Cycle next layout preset", "layouts"),
        new("cyclePrevious", 9, 0x43, "Cycle previous layout preset", "layouts",
            DefaultModifiersOverride: ModAlt | ModWin | ModShift | ModNoRepeat),
        new("editRegions", 8, 0x45, "Open the full-screen zone editor", "layouts"),
        new("aspect", 4, 0x41, "Apply aspect-aware column layout", "layouts"),
        new("center", 10, 0x4E, "Center window in zone (or on monitor)", "snap"),
        new("expand", 11, 0xDB, "Expand window into neighboring zone", "snap"), // [
        new("contract", 12, 0xDD, "Contract window toward current zone", "snap"), // ]
        new("swap", 13, 0xDC, "Swap with window in neighboring zone", "snap"), // \
        new("zoneCycle", 14, 0x09, "Cycle focus among windows in the same zone", "snap"), // Tab
        new("monitorNext", 15, 0x4D, "Move window to next monitor", "snap"),
        new("monitorPrev", 16, 0x4D, "Move window to previous monitor", "snap",
            DefaultModifiersOverride: ModAlt | ModWin | ModShift | ModNoRepeat),
        new("showLatch", 17, 0x4C, "Show / focus the Latch studio window", "layouts"),
        new("tileAll", 18, 0x54, "Tile open windows into active layout zones", "layouts"),
        new("forceBorderless", 5, 0x42, "Force borderless into zone (pin while open)", "force"),
        new("pinToggle", 7, 0x50, "Toggle continuous borderless pin", "force"),
        new("unpin", 6, 0x55, "Unlatch window / stop borderless pin", "force"),
        new("alwaysOnTop", 19, 0x4F, "Toggle always-on-top for focused window", "force"),
        new("opacityDown", 20, 0xBD, "Decrease focused window opacity", "force"), // -
        new("opacityUp", 21, 0xBB, "Increase focused window opacity", "force"), // =
        new("snapUndo", 22, 0x5A, "Undo last snap", "snap"), // Z
        new("zone1", 101, 0x31, "Send active window to zone 1", "snap"),
        new("zone2", 102, 0x32, "Send active window to zone 2", "snap"),
        new("zone3", 103, 0x33, "Send active window to zone 3", "snap"),
        new("zone4", 104, 0x34, "Send active window to zone 4", "snap"),
        new("zone5", 105, 0x35, "Send active window to zone 5", "snap"),
        new("zone6", 106, 0x36, "Send active window to zone 6", "snap"),
        new("zone7", 107, 0x37, "Send active window to zone 7", "snap"),
        new("zone8", 108, 0x38, "Send active window to zone 8", "snap"),
        new("zone9", 109, 0x39, "Send active window to zone 9", "snap"),
    ];

    public static IReadOnlyList<ActionDef> Actions => AllActions;

    public static ActionDef? Find(string actionId) =>
        AllActions.FirstOrDefault(a => string.Equals(a.Id, actionId, StringComparison.OrdinalIgnoreCase));

    public static HotkeyBindingDto DefaultFor(string actionId)
    {
        var def = Find(actionId)
            ?? throw new ArgumentException($"Unknown shortcut action: {actionId}", nameof(actionId));
        return new HotkeyBindingDto
        {
            Modifiers = def.DefaultModifiersOverride ?? DefaultModifiers,
            VirtualKey = def.DefaultVirtualKey,
        };
    }

    public static HotkeyBindingDto Resolve(string actionId, IReadOnlyDictionary<string, HotkeyBindingDto>? shortcuts)
    {
        if (shortcuts is not null && shortcuts.TryGetValue(actionId, out var stored))
        {
            if (stored.VirtualKey <= 0)
            {
                return new HotkeyBindingDto
                {
                    Modifiers = 0,
                    VirtualKey = 0,
                };
            }

            return new HotkeyBindingDto
            {
                Modifiers = NormalizeModifiers(stored.Modifiers),
                VirtualKey = stored.VirtualKey,
            };
        }

        return DefaultFor(actionId);
    }

    public static bool IsDefaultBinding(string actionId, HotkeyBindingDto resolved)
    {
        var def = DefaultFor(actionId);
        return resolved.VirtualKey == def.VirtualKey
               && NormalizeModifiers(resolved.Modifiers) == NormalizeModifiers(def.Modifiers);
    }

    public static int NormalizeModifiers(int modifiers)
    {
        var baseMods = modifiers & (ModAlt | ModControl | ModShift | ModWin);
        return baseMods == 0 ? 0 : (baseMods | ModNoRepeat);
    }

    public static string[] ModifierParts(int modifiers)
    {
        var parts = new List<string>(4);
        var baseMods = modifiers & (ModAlt | ModControl | ModShift | ModWin);
        if ((baseMods & ModControl) != 0)
        {
            parts.Add("Ctrl");
        }

        if ((baseMods & ModShift) != 0)
        {
            parts.Add("Shift");
        }

        if ((baseMods & ModAlt) != 0)
        {
            parts.Add("Alt");
        }

        if ((baseMods & ModWin) != 0)
        {
            parts.Add("Win");
        }

        return [.. parts];
    }

    public static string FormatDisplay(HotkeyBindingDto binding)
    {
        if (binding.VirtualKey <= 0)
        {
            return "Disabled";
        }

        return FormatDisplay(binding.Modifiers, binding.VirtualKey);
    }

    public static string FormatDisplay(int modifiers, int virtualKey)
    {
        if (virtualKey <= 0)
        {
            return "Disabled";
        }

        var parts = new List<string>(ModifierParts(modifiers))
        {
            FormatVirtualKey(virtualKey),
        };
        return string.Join("+", parts);
    }

    public static string[] DisplayParts(HotkeyBindingDto binding) =>
        binding.VirtualKey <= 0
            ? ["Disabled"]
            : FormatDisplay(binding).Split('+', StringSplitOptions.RemoveEmptyEntries);

    public static string FormatVirtualKey(int vk) => vk switch
    {
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x60 and <= 0x69 => $"Num {vk - 0x60}",
        0x6A => "Num *",
        0x6B => "Num +",
        0x6D => "Num -",
        0x6E => "Num .",
        0x6F => "Num /",
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => "Enter",
        0x1B => "Esc",
        0x20 => "Space",
        0x21 => "PgUp",
        0x22 => "PgDn",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "←",
        0x26 => "↑",
        0x27 => "→",
        0x28 => "↓",
        0x2D => "Ins",
        0x2E => "Del",
        0xBA => ";",
        0xBB => "=",
        0xBC => ",",
        0xBD => "-",
        0xBE => ".",
        0xBF => "/",
        0xC0 => "`",
        0xDB => "[",
        0xDC => "\\",
        0xDD => "]",
        0xDE => "'",
        _ => $"VK{vk:X}",
    };
}
