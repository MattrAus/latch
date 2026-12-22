namespace Latch.Core.Recipes;

public enum AppSnapMode
{
    None,
    Soft,
    ForceBorderless,
}

/// <summary>When an app rule should fire.</summary>
public enum AppRuleTrigger
{
    /// <summary>Window first shown (default launch behavior).</summary>
    Shown = 0,

    /// <summary>Window gains focus.</summary>
    Focus = 1,

    /// <summary>Window restored from minimize.</summary>
    Restore = 2,
}

/// <summary>
/// When a top-level window for matching exe appears (or focuses/restores), apply a preset on a monitor and optionally snap the window.
/// </summary>
public sealed class AppLayoutRule
{
    /// <summary>When false, the rule is kept but never fires.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Exe file name, e.g. discord.exe (case-insensitive).</summary>
    public required string ExeName { get; init; }

    /// <summary>Optional full executable path on disk (for icon/name resolution when not running).</summary>
    public string? ExePath { get; init; }

    /// <summary>Preset name from LayoutSession (empty = keep current layout).</summary>
    public required string PresetName { get; init; }

    /// <summary>Optional monitor device key; null = monitor under the new window.</summary>
    public string? MonitorKey { get; init; }

    /// <summary>Optional 0-based zone index to place the window into.</summary>
    public int? TargetZoneIndex { get; init; }

    public bool Flash { get; init; } = true;

    public bool RestoreOnClose { get; init; } = true;

    public AppSnapMode SnapMode { get; init; } = AppSnapMode.Soft;

    /// <summary>Seconds to re-assert when SnapMode is ForceBorderless; null = 15s default.</summary>
    public int? ForceSeconds { get; init; }

    public AppRuleTrigger Trigger { get; init; } = AppRuleTrigger.Shown;

    /// <summary>Delay before applying the rule (milliseconds). 0 = immediate.</summary>
    public int DelayMs { get; init; }

    /// <summary>When false, apply layout/snap without activating the target window.</summary>
    public bool StealFocus { get; init; } = true;

    /// <summary>Exe names that should never match this rule (case-insensitive file names).</summary>
    public IReadOnlyList<string> ExcludeExeNames { get; init; } = Array.Empty<string>();
}
