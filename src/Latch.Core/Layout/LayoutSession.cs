using Latch.Core.Presets;
using Latch.Core.Regions;

namespace Latch.Core.Layout;

/// <summary>
/// In-memory active layout per monitor key, plus named presets.
/// </summary>
public sealed class LayoutSession
{
    private readonly object _gate = new();
    private readonly Dictionary<string, RegionLayout> _activeByMonitor = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RegionLayout> _presets = [.. BuiltinPresets.All];
    private readonly Dictionary<string, int> _cycleIndex = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<RegionLayout> Presets
    {
        get
        {
            lock (_gate)
            {
                return _presets.ToArray();
            }
        }
    }

    public event Action? Changed;

    public RegionLayout GetActive(string monitorKey) =>
        GetActive(monitorKey, workAreaHint: null);

    public RegionLayout GetActive(string monitorKey, RegionRect? workAreaHint)
    {
        lock (_gate)
        {
            if (_activeByMonitor.TryGetValue(monitorKey, out var layout))
            {
                return layout;
            }

            // Prefer a real builtin preset — do not invent aspect-aware "N-column" ad-hoc layouts here.
            // Those stay available via the Aspect Columns hotkey / tray action only.
            var fallback = BuiltinPresets.TwoWayHorizontal();
            _activeByMonitor[monitorKey] = fallback;
            return fallback;
        }
    }

    public RegionLayout? FindPreset(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        lock (_gate)
        {
            return _presets.FirstOrDefault(p =>
                string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void SetActive(string monitorKey, RegionLayout layout)
    {
        lock (_gate)
        {
            _activeByMonitor[monitorKey] = layout;
        }

        Changed?.Invoke();
    }

    public RegionLayout ApplyPreset(string monitorKey, string presetName)
    {
        var preset = FindPreset(presetName)
            ?? throw new ArgumentException($"Unknown preset '{presetName}'.", nameof(presetName));

        SetActive(monitorKey, preset);
        return preset;
    }

    public RegionLayout CyclePresets(string monitorKey, IReadOnlyList<string>? names = null, int direction = 1)
    {
        RegionLayout next;
        lock (_gate)
        {
            var pool = names is { Count: > 0 }
                ? names
                    .Select(n => string.IsNullOrWhiteSpace(n)
                        ? null
                        : _presets.FirstOrDefault(p => string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase)))
                    .Where(p => p is not null)
                    .Cast<RegionLayout>()
                    .ToList()
                : _presets.ToList();

            if (pool.Count == 0)
            {
                return GetActive(monitorKey);
            }

            var step = direction < 0 ? -1 : 1;
            var key = monitorKey + "::" + string.Join("|", pool.Select(p => p.Name));
            _cycleIndex.TryGetValue(key, out var index);
            index = ((index + step) % pool.Count + pool.Count) % pool.Count;
            _cycleIndex[key] = index;
            next = pool[index];
            _activeByMonitor[monitorKey] = next;
        }

        Changed?.Invoke();
        return next;
    }

    /// <summary>Apply preset by 0-based index in the current pool (all presets). Returns null if out of range.</summary>
    public RegionLayout? ApplyPresetByIndex(string monitorKey, int index)
    {
        RegionLayout? next;
        lock (_gate)
        {
            if (index < 0 || index >= _presets.Count)
            {
                return null;
            }

            next = _presets[index];
            _activeByMonitor[monitorKey] = next;
            var key = monitorKey + "::" + string.Join("|", _presets.Select(p => p.Name));
            _cycleIndex[key] = index;
        }

        Changed?.Invoke();
        return next;
    }

    public void AddOrReplacePreset(RegionLayout layout)
    {
        if (string.IsNullOrWhiteSpace(layout.Name))
        {
            throw new ArgumentException("Preset must have a name.", nameof(layout));
        }

        lock (_gate)
        {
            var existing = _presets.FindIndex(p =>
                string.Equals(p.Name, layout.Name, StringComparison.OrdinalIgnoreCase));
            if (existing >= 0)
            {
                _presets[existing] = layout;
            }
            else
            {
                _presets.Add(layout);
            }

            // Keep any active monitors referencing this preset name in sync.
            foreach (var monKey in _activeByMonitor.Keys.ToList())
            {
                if (string.Equals(_activeByMonitor[monKey].Name, layout.Name, StringComparison.OrdinalIgnoreCase))
                {
                    _activeByMonitor[monKey] = layout;
                }
            }
        }

        Changed?.Invoke();
    }

    public string NextUniquePresetName(string baseName)
    {
        var trimmed = string.IsNullOrWhiteSpace(baseName) ? "Custom Layout" : baseName.Trim();
        if (FindPreset(trimmed) is null)
        {
            return trimmed;
        }

        for (var i = 2; i < 100; i++)
        {
            var candidate = $"{trimmed} {i}";
            if (FindPreset(candidate) is null)
            {
                return candidate;
            }
        }

        return $"{trimmed} {DateTime.Now:HHmmss}";
    }

    public bool RenamePreset(string oldName, string newName)
    {
        newName = newName.Trim();
        if (string.IsNullOrWhiteSpace(oldName) || string.IsNullOrWhiteSpace(newName))
        {
            return false;
        }

        lock (_gate)
        {
            var idx = _presets.FindIndex(p =>
                string.Equals(p.Name, oldName, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                return false;
            }

            // Prevent clobbering a different preset with the same target name.
            var conflict = _presets.FindIndex(p =>
                string.Equals(p.Name, newName, StringComparison.OrdinalIgnoreCase));
            if (conflict >= 0 && conflict != idx)
            {
                return false;
            }

            var renamed = new RegionLayout
            {
                Name = newName,
                Splits = _presets[idx].Splits,
            };
            _presets[idx] = renamed;

            foreach (var monKey in _activeByMonitor.Keys.ToList())
            {
                if (string.Equals(_activeByMonitor[monKey].Name, oldName, StringComparison.OrdinalIgnoreCase))
                {
                    _activeByMonitor[monKey] = renamed;
                }
            }
        }

        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Drops in-memory active layouts for monitors that are no longer connected.
    /// Saved defaults stay in config so a reconnected display can restore them.
    /// </summary>
    public void DropInactiveMonitors(IEnumerable<string> liveMonitorKeys)
    {
        ArgumentNullException.ThrowIfNull(liveMonitorKeys);

        var live = new HashSet<string>(
            liveMonitorKeys.Where(key => !string.IsNullOrWhiteSpace(key)),
            StringComparer.OrdinalIgnoreCase);

        var changed = false;
        lock (_gate)
        {
            foreach (var key in _activeByMonitor.Keys.ToList())
            {
                if (live.Contains(key))
                {
                    continue;
                }

                _activeByMonitor.Remove(key);
                changed = true;
            }

            foreach (var cycleKey in _cycleIndex.Keys.ToList())
            {
                var separator = cycleKey.IndexOf("::", StringComparison.Ordinal);
                var monitorKey = separator >= 0 ? cycleKey[..separator] : cycleKey;
                if (!live.Contains(monitorKey))
                {
                    _cycleIndex.Remove(cycleKey);
                    changed = true;
                }
            }
        }

        if (changed)
        {
            Changed?.Invoke();
        }
    }

    public bool RemoveCustomPreset(string name)
    {
        lock (_gate)
        {
            var removed = _presets.RemoveAll(p =>
                string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (removed <= 0)
            {
                return false;
            }

            foreach (var monKey in _activeByMonitor.Keys.ToList())
            {
                if (string.Equals(_activeByMonitor[monKey].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    _activeByMonitor[monKey] = BuiltinPresets.TwoWayHorizontal();
                }
            }
        }

        Changed?.Invoke();
        return true;
    }
}
