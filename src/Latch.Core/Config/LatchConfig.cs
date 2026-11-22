using Latch.Core.Recipes;
using Latch.Core.Regions;

namespace Latch.Core.Config;

public sealed class LatchConfig
{
    public GeneralSettingsDto General { get; set; } = new();

    public UpdatesSettingsDto Updates { get; set; } = new();

    public TelemetrySettingsDto Telemetry { get; set; } = new();

    public List<AppLayoutRuleDto> AppRules { get; set; } = [];

    public List<PresetDto> CustomPresets { get; set; } = [];

    public Dictionary<string, PresetDto> ActiveLayouts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-monitor preset name to restore when app rules release (RestoreOnClose).</summary>
    public Dictionary<string, string> DefaultLayouts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Global RegisterHotKey bindings keyed by <see cref="HotkeyCatalog"/> action id.</summary>
    public Dictionary<string, HotkeyBindingDto> Shortcuts { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

public sealed class UpdatesSettingsDto
{
    /// <summary>https://github.com/owner/repo — leave empty to use the build-time default.</summary>
    public string? GitHubRepoUrl { get; set; }

    /// <summary>When true, check GitHub Releases shortly after startup (installed builds only).</summary>
    public bool CheckOnStartup { get; set; }
}

public sealed class TelemetrySettingsDto
{
    /// <summary>True only after the user consents to anonymous usage stats.</summary>
    public bool Enabled { get; set; }

    /// <summary>Random anonymous UUID; wiped to null immediately if telemetry is turned off.</summary>
    public string? InstallId { get; set; }

    /// <summary>Last version reported to distinguish install vs update vs heartbeat.</summary>
    public string? LastReportedVersion { get; set; }

    /// <summary>Optional custom ingest URL override; empty uses build-time LatchTelemetryUrl.</summary>
    public string? EndpointUrl { get; set; }
}

public sealed class GeneralSettingsDto
{
    /// <summary>True once the 1-card Welcome setup has been completed.</summary>
    public bool FirstRunCompleted { get; set; }

    /// <summary>Launch Latch automatically in the system tray when signing into Windows.</summary>
    public bool StartWithWindows { get; set; }

    /// <summary>Relaunch Latch elevated (and use a Highest-privilege logon task when StartWithWindows is on) for elevated games.</summary>
    public bool AlwaysRunAsAdmin { get; set; }

    /// <summary>Hold Shift while dragging any window title bar to snap into the hovered zone.</summary>
    public bool ShiftDragSnap { get; set; } = true;

    /// <summary>Maximizing a window snaps it to its current zone instead of covering the whole monitor (hold Shift while maximizing to bypass).</summary>
    public bool SnapOnMaximize { get; set; } = true;

    /// <summary>
    /// Hover the maximize / restore caption button to show Latch's zone flyout (Win11 Snap Layouts–style,
    /// Latch-owned overlay — does not hook Explorer / ShellExperienceHost).
    /// </summary>
    public bool CaptionSnapFlyout { get; set; } = true;

    /// <summary>Smoothly interpolate window bounds and zone preview overlays when snapping (respects OS accessibility animation settings).</summary>
    public bool AnimateWindowSnap { get; set; } = true;

    /// <summary>Win+Arrow moves the focused window across Latch zones (WH_KEYBOARD_LL; suppresses Start Menu on chord).</summary>
    public bool WinArrowSnap { get; set; } = true;

    /// <summary>Gap in physical pixels around snapped windows (0 = edge-to-edge).</summary>
    public int ZoneGapPx { get; set; } = 0;

    /// <summary>Opens in the browser when the user clicks Donate. Leave empty to hide the button.</summary>
    public string? DonateUrl { get; set; }

    public string DonateLabel { get; set; } = "Support Latch";
}

public sealed class AppLayoutRuleDto
{
    public string ExeName { get; set; } = "";

    public string? ExePath { get; set; }

    public string PresetName { get; set; } = "";

    public string? MonitorKey { get; set; }

    public int? TargetZoneIndex { get; set; }

    public bool Flash { get; set; } = true;

    public bool RestoreOnClose { get; set; } = true;

    /// <summary>none | soft | forceBorderless</summary>
    public string SnapMode { get; set; } = "soft";

    public int? ForceSeconds { get; set; }

    public AppLayoutRule ToRule() => new()
    {
        ExeName = ExeName,
        ExePath = string.IsNullOrWhiteSpace(ExePath) ? null : ExePath,
        PresetName = PresetName,
        MonitorKey = MonitorKey,
        TargetZoneIndex = TargetZoneIndex,
        Flash = Flash,
        RestoreOnClose = RestoreOnClose,
        SnapMode = SnapMode?.ToLowerInvariant() switch
        {
            "forceborderless" => AppSnapMode.ForceBorderless,
            "none" => AppSnapMode.None,
            _ => AppSnapMode.Soft,
        },
        ForceSeconds = ForceSeconds,
    };
}

public sealed class PresetDto
{
    public string? Name { get; set; }

    public SplitDto? Splits { get; set; }

    public RegionLayout ToLayout() =>
        Splits is null
            ? RegionLayout.FullMonitor(Name)
            : RegionLayout.FromSplit(Name, Splits.ToNode());

    public static PresetDto FromLayout(RegionLayout layout) => new()
    {
        Name = layout.Name,
        Splits = layout.Splits is null ? null : SplitDto.FromNode(layout.Splits),
    };
}

public sealed class SplitDto
{
    public string Orientation { get; set; } = "Horizontal";

    public double Distance { get; set; } = 0.5;

    public SplitDto? Child1 { get; set; }

    public SplitDto? Child2 { get; set; }

    public SplitNode ToNode() => new()
    {
        Orientation = string.Equals(Orientation, "Vertical", StringComparison.OrdinalIgnoreCase)
            ? SplitOrientation.Vertical
            : SplitOrientation.Horizontal,
        Distance = Distance,
        Child1 = Child1?.ToNode(),
        Child2 = Child2?.ToNode(),
    };

    public static SplitDto FromNode(SplitNode node) => new()
    {
        Orientation = node.Orientation.ToString(),
        Distance = node.Distance,
        Child1 = node.Child1 is null ? null : FromNode(node.Child1),
        Child2 = node.Child2 is null ? null : FromNode(node.Child2),
    };
}
