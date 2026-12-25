using Latch.Core.Presets;
using Latch.Core.Recipes;
using Latch.Core.Regions;

namespace Latch.Core.Config;

public sealed class LatchConfig
{
    /// <summary>On-disk settings schema. Missing or 0 is treated as the pre-schema 0.1.x file.</summary>
    public int SchemaVersion { get; set; }

    public GeneralSettingsDto General { get; set; } = new();

    public UpdatesSettingsDto Updates { get; set; } = new();

    public TelemetrySettingsDto Telemetry { get; set; } = new();

    public List<AppLayoutRuleDto> AppRules { get; set; } = [];

    public List<WorkspaceProfileDto> WorkspaceProfiles { get; set; } = [];

    /// <summary>Global exe names that never match any app rule.</summary>
    public List<string> RuleExcludeExeNames { get; set; } = [];

    public List<PresetDto> CustomPresets { get; set; } = [];

    public Dictionary<string, PresetDto> ActiveLayouts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-monitor preset name to restore when app rules release (RestoreOnClose).</summary>
    public Dictionary<string, string> DefaultLayouts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Global RegisterHotKey bindings keyed by <see cref="HotkeyCatalog"/> action id.</summary>
    public Dictionary<string, HotkeyBindingDto> Shortcuts { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Soft spatial memory: key = "{exe}|{monitorKey}" → last snapped zone hint.
    /// Never auto-places; only biases drag / Win+Arrow.
    /// </summary>
    public Dictionary<string, SpatialHintDto> SpatialHints { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

public sealed class SpatialHintDto
{
    public int ZoneIndex { get; set; }

    public string? LayoutName { get; set; }

    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class UpdatesSettingsDto
{
    /// <summary>When true, check GitHub Releases shortly after startup (installed builds only).</summary>
    public bool CheckOnStartup { get; set; }

    /// <summary>When true, include GitHub pre-releases (beta builds) in update checks. Default is stable only.</summary>
    public bool ReceiveBetaUpdates { get; set; }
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

    /// <summary>When false, dragging never engages zone snap.</summary>
    public bool DragSnapEnabled { get; set; } = true;

    /// <summary>
    /// Modifier chord required while dragging (Ctrl/Alt/Shift/Win bits).
    /// <c>0</c> = snap on plain drag; default is Shift.
    /// </summary>
    public int DragSnapModifiers { get; set; } = HotkeyCatalog.ModShift;

    /// <summary>Legacy mode string (<c>disabled</c>/<c>drag</c>/<c>shiftDrag</c>); migrated on load.</summary>
    public string? DragSnapMode { get; set; }

    /// <summary>Legacy bool; migrated on load.</summary>
    public bool? ShiftDragSnap { get; set; }

    /// <summary>Maximizing a window snaps it to its current zone instead of covering the whole monitor (hold Alt while maximizing to bypass).</summary>
    public bool SnapOnMaximize { get; set; } = true;

    /// <summary>
    /// Hover maximize to show Latch's zone picker. While enabled, Windows' native snap-layouts flyout
    /// is suppressed via EnableSnapAssistFlyout so the shell UI does not cover Latch.
    /// </summary>
    public bool CaptionSnapFlyout { get; set; } = true;

    /// <summary>Smoothly interpolate window bounds and zone preview overlays when snapping (respects OS accessibility animation settings).</summary>
    public bool AnimateWindowSnap { get; set; } = true;

    /// <summary>Win+Arrow moves the focused window across Latch zones (WH_KEYBOARD_LL; suppresses Start Menu on chord).</summary>
    public bool WinArrowSnap { get; set; } = true;

    /// <summary>Prefer empty zones over stacking when dragging or using Win+Arrow.</summary>
    public bool PreferEmptyZones { get; set; } = true;

    /// <summary>When a latched window vacates a zone, slide a seam-adjacent window into it (one hop).</summary>
    public bool PackOnVacate { get; set; }

    /// <summary>Remember last snapped zone per exe/monitor as a soft drag / Win+Arrow hint (never auto-places).</summary>
    public bool SoftSpatialMemory { get; set; } = true;

    /// <summary>Gap in physical pixels around snapped windows (0 = edge-to-edge).</summary>
    public int ZoneGapPx { get; set; } = 0;
}

public sealed class AppLayoutRuleDto
{
    /// <summary>When false, the rule is kept but never fires. Defaults true for older configs.</summary>
    public bool Enabled { get; set; } = true;

    public string ExeName { get; set; } = "";

    public string? ExePath { get; set; }

    public string PresetName { get; set; } = "";

    public string? MonitorKey { get; set; }

    public int? TargetZoneIndex { get; set; }

    /// <summary>Legacy aspect-pocket role (pocket | leftDock | rightDock). Mapped into TargetZoneIndex on load.</summary>
    public string? TargetZoneRole { get; set; }

    public bool Flash { get; set; } = true;

    public bool RestoreOnClose { get; set; } = true;

    /// <summary>none | soft | forceBorderless</summary>
    public string SnapMode { get; set; } = "soft";

    public int? ForceSeconds { get; set; }

    /// <summary>shown | focus | restore</summary>
    public string Trigger { get; set; } = "shown";

    public int DelayMs { get; set; }

    public bool StealFocus { get; set; } = true;

    public List<string> ExcludeExeNames { get; set; } = [];

    public AppLayoutRule ToRule() => new()
    {
        Enabled = Enabled,
        ExeName = ExeName,
        ExePath = string.IsNullOrWhiteSpace(ExePath) ? null : ExePath,
        PresetName = PresetName,
        MonitorKey = MonitorKey,
        TargetZoneIndex = TargetZoneIndex ?? ResolveLegacyTargetZoneRole(TargetZoneRole),
        Flash = Flash,
        RestoreOnClose = RestoreOnClose,
        SnapMode = SnapMode?.ToLowerInvariant() switch
        {
            "forceborderless" => AppSnapMode.ForceBorderless,
            "none" => AppSnapMode.None,
            _ => AppSnapMode.Soft,
        },
        ForceSeconds = ForceSeconds,
        Trigger = Trigger?.ToLowerInvariant() switch
        {
            "focus" => AppRuleTrigger.Focus,
            "restore" => AppRuleTrigger.Restore,
            _ => AppRuleTrigger.Shown,
        },
        DelayMs = Math.Max(0, DelayMs),
        StealFocus = StealFocus,
        ExcludeExeNames = ExcludeExeNames?
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e.Trim())
            .ToArray() ?? [],
    };

    private static int? ResolveLegacyTargetZoneRole(string? role) =>
        role?.Trim().ToLowerInvariant() switch
        {
            "leftdock" => 0,
            "pocket" => 1,
            "rightdock" => 2,
            _ => null,
        };
}

public sealed class WorkspaceProfileDto
{
    public string Name { get; set; } = "";

    public List<WorkspacePlacementDto> Placements { get; set; } = [];

    public WorkspaceProfile ToProfile() => new()
    {
        Name = Name,
        Placements = Placements.Select(p => p.ToPlacement()).ToArray(),
    };
}

public sealed class WorkspacePlacementDto
{
    public string ExeName { get; set; } = "";

    public string? MonitorKey { get; set; }

    public int ZoneIndex { get; set; }

    public string? PresetName { get; set; }

    public WorkspacePlacement ToPlacement() => new()
    {
        ExeName = ExeName,
        MonitorKey = MonitorKey,
        ZoneIndex = ZoneIndex,
        PresetName = PresetName,
    };
}

/// <summary>Legacy game-pocket JSON shape. Converted to Ultra-wide three-way on load.</summary>
public sealed class AspectPocketDto
{
    public double AspectRatio { get; set; } = 16.0 / 9.0;
}

public sealed class PresetDto
{
    public string? Name { get; set; }

    public SplitDto? Splits { get; set; }

    /// <summary>Legacy field — migrated to a three-column split tree in <see cref="ToLayout"/>.</summary>
    public AspectPocketDto? AspectPocket { get; set; }

    public RegionLayout ToLayout()
    {
        if (AspectPocket is not null)
        {
            // Former game-pocket layouts become an editable ultra-wide three-way split.
            var migrated = BuiltinPresets.UltraWideThreeWay();
            return RegionLayout.FromSplit(Name ?? migrated.Name, migrated.Splits!);
        }

        return Splits is null
            ? RegionLayout.FullMonitor(Name)
            : RegionLayout.FromSplit(Name, Splits.ToNode());
    }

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
