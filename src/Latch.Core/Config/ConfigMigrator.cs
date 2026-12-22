namespace Latch.Core.Config;

public static class ConfigMigrator
{
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    /// Normalizes missing collections and applies in-place migrations.
    /// Returns true when the caller should persist the upgraded file.
    /// </summary>
    public static bool NormalizeAndMigrate(LatchConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var changed = false;
        if (config.SchemaVersion <= 0)
        {
            config.SchemaVersion = CurrentSchemaVersion;
            changed = true;
        }

        config.General ??= new GeneralSettingsDto();
        config.Updates ??= new UpdatesSettingsDto();
        config.Telemetry ??= new TelemetrySettingsDto();
        config.AppRules ??= [];
        config.WorkspaceProfiles ??= [];
        config.RuleExcludeExeNames ??= [];
        config.CustomPresets ??= [];
        config.ActiveLayouts ??= new Dictionary<string, PresetDto>(StringComparer.OrdinalIgnoreCase);
        config.DefaultLayouts ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        config.Shortcuts ??= new Dictionary<string, HotkeyBindingDto>(StringComparer.OrdinalIgnoreCase);
        config.SpatialHints ??= new Dictionary<string, SpatialHintDto>(StringComparer.OrdinalIgnoreCase);

        if (MigrateDragSnapMode(config.General))
        {
            changed = true;
        }

        foreach (var rule in config.AppRules)
        {
            if (string.IsNullOrWhiteSpace(rule.TargetZoneRole))
            {
                continue;
            }

            if (rule.TargetZoneIndex is null)
            {
                rule.TargetZoneIndex = rule.ToRule().TargetZoneIndex;
                changed = true;
            }

            rule.TargetZoneRole = null;
            changed = true;
        }

        if (config.SchemaVersion < CurrentSchemaVersion)
        {
            config.SchemaVersion = CurrentSchemaVersion;
            changed = true;
        }

        return changed;
    }

    public static bool MigrateDragSnapMode(GeneralSettingsDto general)
    {
        ArgumentNullException.ThrowIfNull(general);

        var beforeEnabled = general.DragSnapEnabled;
        var beforeModifiers = general.DragSnapModifiers;
        var hadLegacy = general.DragSnapMode is not null || general.ShiftDragSnap is not null;

        if (hadLegacy)
        {
            var binding = DragSnapModes.Resolve(
                enabled: null,
                modifiers: null,
                legacyMode: general.DragSnapMode,
                legacyBool: general.ShiftDragSnap);
            general.DragSnapEnabled = binding.Enabled;
            general.DragSnapModifiers = binding.BaseModifiers;
        }
        else
        {
            general.DragSnapModifiers &= HotkeyCatalog.ModAlt
                | HotkeyCatalog.ModControl
                | HotkeyCatalog.ModShift
                | HotkeyCatalog.ModWin;
        }

        general.DragSnapMode = null;
        general.ShiftDragSnap = null;

        return hadLegacy
               || beforeEnabled != general.DragSnapEnabled
               || beforeModifiers != general.DragSnapModifiers;
    }

    public static LatchConfig CreateFactoryDefault() => new()
    {
        SchemaVersion = CurrentSchemaVersion,
        General = new GeneralSettingsDto
        {
            DragSnapEnabled = true,
            DragSnapModifiers = HotkeyCatalog.ModShift,
            SnapOnMaximize = true,
            CaptionSnapFlyout = true,
            AnimateWindowSnap = true,
            WinArrowSnap = true,
            ZoneGapPx = 0,
        },
        AppRules =
        [
            new AppLayoutRuleDto
            {
                ExeName = "Discord.exe",
                PresetName = "Two on the right",
                TargetZoneIndex = 1,
                Flash = true,
                RestoreOnClose = true,
                SnapMode = "soft",
            },
        ],
    };
}
