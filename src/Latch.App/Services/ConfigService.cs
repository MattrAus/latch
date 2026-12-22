using System.IO;
using Latch.App.Native;
using Latch.Core.Config;
using Latch.Core.Layout;
using Latch.Core.Presets;
using Latch.Core.Recipes;
using Latch.Core.Regions;

namespace Latch.App.Services;

public sealed class ConfigService
{
    private readonly string _configPath;
    private readonly object _sync = new();
    private LatchConfig _cached = new();

    public ConfigService(string? configPath = null)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "Latch");
        Directory.CreateDirectory(dir);
        _configPath = configPath ?? Path.Combine(dir, "config.json");
    }

    public string ConfigPath => _configPath;

    public GeneralSettingsDto General => _cached.General;

    public TelemetrySettingsDto Telemetry => _cached.Telemetry ??= new TelemetrySettingsDto();

    public IReadOnlyDictionary<string, string> DefaultLayouts =>
        _cached.DefaultLayouts ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public string? GetDefaultLayoutName(string monitorKey)
    {
        if (string.IsNullOrWhiteSpace(monitorKey))
        {
            return null;
        }

        _cached.DefaultLayouts ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        return _cached.DefaultLayouts.TryGetValue(monitorKey, out var name) && !string.IsNullOrWhiteSpace(name)
            ? name
            : null;
    }

    public void SetDefaultLayout(string monitorKey, string? presetName)
    {
        if (string.IsNullOrWhiteSpace(monitorKey))
        {
            return;
        }

        _cached.DefaultLayouts ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(presetName))
        {
            _cached.DefaultLayouts.Remove(monitorKey);
        }
        else
        {
            _cached.DefaultLayouts[monitorKey] = presetName.Trim();
        }

        Save(_cached);
    }

    public void RenameDefaultLayoutReference(string oldName, string newName)
    {
        if (_cached.DefaultLayouts is null || _cached.DefaultLayouts.Count == 0)
        {
            return;
        }

        foreach (var key in _cached.DefaultLayouts.Keys.ToList())
        {
            if (string.Equals(_cached.DefaultLayouts[key], oldName, StringComparison.OrdinalIgnoreCase))
            {
                _cached.DefaultLayouts[key] = newName.Trim();
            }
        }
    }

    public void RemoveDefaultLayoutReferences(string presetName)
    {
        if (_cached.DefaultLayouts is null || _cached.DefaultLayouts.Count == 0)
        {
            return;
        }

        foreach (var key in _cached.DefaultLayouts.Keys
                     .Where(k => string.Equals(_cached.DefaultLayouts[k], presetName, StringComparison.OrdinalIgnoreCase))
                     .ToList())
        {
            _cached.DefaultLayouts.Remove(key);
        }
    }

    public LatchConfig LoadOrCreateDefault()
    {
        if (!File.Exists(_configPath))
        {
            _cached = new LatchConfig
            {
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
            Save(_cached);
            return _cached;
        }

        try
        {
            _cached = ConfigSerializer.Deserialize(File.ReadAllText(_configPath));
            _cached.General ??= new GeneralSettingsDto();
            _cached.Updates ??= new UpdatesSettingsDto();
            _cached.Telemetry ??= new TelemetrySettingsDto();
            _cached.DefaultLayouts ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _cached.Shortcuts ??= new Dictionary<string, HotkeyBindingDto>(StringComparer.OrdinalIgnoreCase);
            _cached.SpatialHints ??= new Dictionary<string, SpatialHintDto>(StringComparer.OrdinalIgnoreCase);
            MigrateDragSnapMode(_cached.General);
            return _cached;
        }
        catch
        {
            _cached = new LatchConfig();
            return _cached;
        }
    }

    private static void MigrateDragSnapMode(GeneralSettingsDto general)
    {
        if (general.DragSnapMode is not null || general.ShiftDragSnap is not null)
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
    }

    public void Save(LatchConfig config)
    {
        lock (_sync)
        {
            config.General ??= new GeneralSettingsDto();
            MigrateDragSnapMode(config.General);
            _cached = config;
            var serialized = ConfigSerializer.Serialize(config);
            var dir = Path.GetDirectoryName(_configPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmpPath = $"{_configPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(tmpPath, serialized);
                File.Move(tmpPath, _configPath, overwrite: true);
            }
            catch
            {
                try
                {
                    if (File.Exists(tmpPath))
                    {
                        File.Delete(tmpPath);
                    }
                }
                catch
                {
                    // Ignore cleanup error.
                }

                File.WriteAllText(_configPath, serialized);
            }
        }
    }

    public void UpdateGeneral(Action<GeneralSettingsDto> mutate)
    {
        lock (_sync)
        {
            _cached.General ??= new GeneralSettingsDto();
            mutate(_cached.General);
            Save(_cached);
            AdoptPrivilegedConfig();
            WindowsSnapLayoutsPolicy.SyncWithLatchMaximizeZonePicker(
                _cached.General.CaptionSnapFlyout);
        }
    }

    /// <summary>
    /// Aligns the Windows maximize snap-layouts flyout with Latch's maximize zone picker.
    /// Call after initial config load.
    /// </summary>
    public void SyncWindowsSnapLayoutsPolicy() =>
        WindowsSnapLayoutsPolicy.SyncWithLatchMaximizeZonePicker(General.CaptionSnapFlyout);

    public IReadOnlyDictionary<string, HotkeyBindingDto> Shortcuts =>
        _cached.Shortcuts ?? new Dictionary<string, HotkeyBindingDto>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, SpatialHintDto> SpatialHints =>
        _cached.SpatialHints ?? new Dictionary<string, SpatialHintDto>(StringComparer.OrdinalIgnoreCase);

    public void UpdateSpatialHint(string key, SpatialHintDto hint, int maxHints)
    {
        lock (_sync)
        {
            _cached.SpatialHints ??= new Dictionary<string, SpatialHintDto>(StringComparer.OrdinalIgnoreCase);
            _cached.SpatialHints[key] = hint;
            TrimSpatialHints(_cached.SpatialHints, maxHints);
            Save(_cached);
        }
    }

    public void ClearSpatialHints()
    {
        lock (_sync)
        {
            _cached.SpatialHints = new Dictionary<string, SpatialHintDto>(StringComparer.OrdinalIgnoreCase);
            Save(_cached);
        }
    }

    public void PruneSpatialHints(DateTimeOffset cutoffUtc, int maxHints)
    {
        lock (_sync)
        {
            _cached.SpatialHints ??= new Dictionary<string, SpatialHintDto>(StringComparer.OrdinalIgnoreCase);
            var stale = _cached.SpatialHints
                .Where(kv => kv.Value.UpdatedUtc < cutoffUtc)
                .Select(kv => kv.Key)
                .ToList();
            if (stale.Count == 0 && _cached.SpatialHints.Count <= maxHints)
            {
                return;
            }

            foreach (var key in stale)
            {
                _cached.SpatialHints.Remove(key);
            }

            TrimSpatialHints(_cached.SpatialHints, maxHints);
            Save(_cached);
        }
    }

    private static void TrimSpatialHints(Dictionary<string, SpatialHintDto> hints, int maxHints)
    {
        if (hints.Count <= maxHints)
        {
            return;
        }

        foreach (var key in hints
                     .OrderBy(kv => kv.Value.UpdatedUtc)
                     .Take(hints.Count - maxHints)
                     .Select(kv => kv.Key)
                     .ToList())
        {
            hints.Remove(key);
        }
    }

    /// <summary>
    /// Updates a shortcut override. Pass <c>null</c> to reset to default; pass <c>VirtualKey = 0</c> to disable.
    /// </summary>
    public void UpdateShortcut(string actionId, HotkeyBindingDto? binding)
    {
        if (string.IsNullOrWhiteSpace(actionId))
        {
            return;
        }

        lock (_sync)
        {
            _cached.Shortcuts ??= new Dictionary<string, HotkeyBindingDto>(StringComparer.OrdinalIgnoreCase);
            var key = actionId.Trim();
            if (binding is null)
            {
                _cached.Shortcuts.Remove(key);
            }
            else if (binding.VirtualKey <= 0)
            {
                _cached.Shortcuts[key] = new HotkeyBindingDto
                {
                    Modifiers = 0,
                    VirtualKey = 0,
                };
            }
            else
            {
                _cached.Shortcuts[key] = new HotkeyBindingDto
                {
                    Modifiers = HotkeyCatalog.NormalizeModifiers(binding.Modifiers),
                    VirtualKey = binding.VirtualKey,
                };
            }

            Save(_cached);
        }
    }

    public void UpdateSettings(Action<UpdatesSettingsDto> mutate)
    {
        lock (_sync)
        {
            _cached.Updates ??= new UpdatesSettingsDto();
            mutate(_cached.Updates);
            Save(_cached);
        }
    }

    public void UpdateTelemetry(Action<TelemetrySettingsDto> mutate)
    {
        lock (_sync)
        {
            _cached.Telemetry ??= new TelemetrySettingsDto();
            mutate(_cached.Telemetry);
            Save(_cached);
        }
    }

    public void ApplyTo(LayoutSession layouts, RecipeStore recipes, WorkspaceProfileStore? workspaces = null)
    {
        var config = LoadOrCreateDefault();
        foreach (var preset in config.CustomPresets)
        {
            var layout = preset.ToLayout();
            if (string.IsNullOrWhiteSpace(layout.Name))
            {
                continue;
            }

            // If a saved custom preset now collides with a newly added built-in name,
            // keep the custom geometry under a unique "(Custom)" name instead of
            // overwriting the built-in preset.
            if (IsBuiltinName(layout.Name))
            {
                layout = new RegionLayout
                {
                    Name = layouts.NextUniquePresetName($"{layout.Name} (Custom)"),
                    Splits = layout.Splits,
                };
            }

            layouts.AddOrReplacePreset(layout);
        }

        foreach (var (key, dto) in config.ActiveLayouts)
        {
            layouts.SetActive(key, dto.ToLayout());
        }

        recipes.ReplaceAll(config.AppRules.Select(r => r.ToRule()));
        workspaces?.ReplaceAll(config.WorkspaceProfiles.Select(p => p.ToProfile()));
        EvaluatePrivilegedTrust();
    }

    /// <summary>
    /// False when this process is elevated and the on-disk rules, shortcuts, or
    /// admin flag no longer match the seal written by an elevated Latch.
    /// Standard (non-elevated) sessions stay trusted: they cannot cross integrity levels.
    /// </summary>
    public bool PrivilegedActionsTrusted { get; private set; } = true;

    /// <summary>
    /// Call after the operator saves preferences, a rule, or a shortcut from this process.
    /// </summary>
    public void AdoptPrivilegedConfig()
    {
        if (!Elevation.IsCurrentProcessElevated())
        {
            PrivilegedActionsTrusted = true;
            return;
        }

        lock (_sync)
        {
            var digest = PrivilegedConfigDigest.Compute(_cached);
            PrivilegedConfigSealStore.Write(digest);
            MandatoryIntegrity.TryMarkFileHigh(_configPath);
            PrivilegedActionsTrusted = true;
        }
    }

    private void EvaluatePrivilegedTrust()
    {
        if (!Elevation.IsCurrentProcessElevated())
        {
            PrivilegedActionsTrusted = true;
            return;
        }

        var digest = PrivilegedConfigDigest.Compute(_cached);
        if (!PrivilegedConfigSealStore.KeyExists())
        {
            PrivilegedConfigSealStore.Write(digest);
            MandatoryIntegrity.TryMarkFileHigh(_configPath);
            PrivilegedActionsTrusted = true;
            return;
        }

        var stored = PrivilegedConfigSealStore.Read();
        PrivilegedActionsTrusted = stored is not null
                                   && stored.Length == digest.Length
                                   && stored.AsSpan().SequenceEqual(digest);
    }

    public void SaveFrom(
        LayoutSession layouts,
        RecipeStore recipes,
        IEnumerable<string> monitorKeys,
        WorkspaceProfileStore? workspaces = null)
    {
        Save(CaptureFrom(layouts, recipes, monitorKeys, workspaces));
    }

    public LatchConfig CaptureFrom(
        LayoutSession layouts,
        RecipeStore recipes,
        IEnumerable<string> monitorKeys,
        WorkspaceProfileStore? workspaces = null)
    {
        return new LatchConfig
        {
            General = _cached.General ?? new GeneralSettingsDto(),
            Updates = _cached.Updates ?? new UpdatesSettingsDto(),
            Telemetry = _cached.Telemetry ?? new TelemetrySettingsDto(),
            RuleExcludeExeNames = [.. _cached.RuleExcludeExeNames ?? []],
            AppRules = recipes.Rules.Select(r => new AppLayoutRuleDto
            {
                Enabled = r.Enabled,
                ExeName = r.ExeName,
                ExePath = r.ExePath,
                PresetName = r.PresetName,
                MonitorKey = r.MonitorKey,
                TargetZoneIndex = r.TargetZoneIndex,
                Flash = r.Flash,
                RestoreOnClose = r.RestoreOnClose,
                SnapMode = r.SnapMode switch
                {
                    AppSnapMode.ForceBorderless => "forceBorderless",
                    AppSnapMode.None => "none",
                    _ => "soft",
                },
                ForceSeconds = r.ForceSeconds,
                Trigger = r.Trigger switch
                {
                    AppRuleTrigger.Focus => "focus",
                    AppRuleTrigger.Restore => "restore",
                    _ => "shown",
                },
                DelayMs = r.DelayMs,
                StealFocus = r.StealFocus,
                ExcludeExeNames = r.ExcludeExeNames.ToList(),
            }).ToList(),
            WorkspaceProfiles = (workspaces?.Profiles ?? [])
                .Select(p => new WorkspaceProfileDto
                {
                    Name = p.Name,
                    Placements = p.Placements.Select(pl => new WorkspacePlacementDto
                    {
                        ExeName = pl.ExeName,
                        MonitorKey = pl.MonitorKey,
                        ZoneIndex = pl.ZoneIndex,
                        PresetName = pl.PresetName,
                    }).ToList(),
                }).ToList(),
            CustomPresets = layouts.Presets
                .Where(p => p.Name is not null && !IsBuiltinName(p.Name))
                .Select(PresetDto.FromLayout)
                .ToList(),
            ActiveLayouts = monitorKeys
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    k => k,
                    k => PresetDto.FromLayout(layouts.GetActive(k)),
                    StringComparer.OrdinalIgnoreCase),
            DefaultLayouts = new Dictionary<string, string>(
                _cached.DefaultLayouts ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase),
            Shortcuts = new Dictionary<string, HotkeyBindingDto>(
                _cached.Shortcuts ?? new Dictionary<string, HotkeyBindingDto>(StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase),
            SpatialHints = new Dictionary<string, SpatialHintDto>(
                _cached.SpatialHints ?? new Dictionary<string, SpatialHintDto>(StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase),
        };
    }

    public static bool IsBuiltinName(string name) =>
        BuiltinPresets.IsBuiltinName(name)
        || name.EndsWith("-column", StringComparison.OrdinalIgnoreCase);
}
