namespace Latch.Core.Recipes;

public sealed class RecipeStore
{
    private readonly List<AppLayoutRule> _rules = [];

    public IReadOnlyList<AppLayoutRule> Rules => _rules;

    public void ReplaceAll(IEnumerable<AppLayoutRule> rules)
    {
        _rules.Clear();
        _rules.AddRange(rules);
    }

    public void Upsert(AppLayoutRule rule, string? originalExeName = null)
    {
        if (!string.IsNullOrWhiteSpace(originalExeName))
        {
            var oldIdx = FindIndexByExe(originalExeName);
            if (oldIdx >= 0)
            {
                // Remove any other entry colliding with the new exe name first.
                for (var i = _rules.Count - 1; i >= 0; i--)
                {
                    if (i != oldIdx && MatchesExe(_rules[i].ExeName, rule.ExeName))
                    {
                        _rules.RemoveAt(i);
                        if (i < oldIdx)
                        {
                            oldIdx--;
                        }
                    }
                }

                _rules[oldIdx] = rule;
                return;
            }
        }

        var idx = FindIndexByExe(rule.ExeName);
        if (idx >= 0)
        {
            _rules[idx] = rule;
        }
        else
        {
            _rules.Add(rule);
        }
    }

    public void AddOrReplace(AppLayoutRule rule) => Upsert(rule);

    public void Add(AppLayoutRule rule) => Upsert(rule);

    public void RenamePresetReferences(string oldPresetName, string newPresetName)
    {
        for (var i = 0; i < _rules.Count; i++)
        {
            var r = _rules[i];
            if (string.Equals(r.PresetName, oldPresetName, StringComparison.OrdinalIgnoreCase))
            {
                _rules[i] = new AppLayoutRule
                {
                    Enabled = r.Enabled,
                    ExeName = r.ExeName,
                    ExePath = r.ExePath,
                    PresetName = newPresetName,
                    MonitorKey = r.MonitorKey,
                    TargetZoneIndex = r.TargetZoneIndex,
                    Flash = r.Flash,
                    RestoreOnClose = r.RestoreOnClose,
                    SnapMode = r.SnapMode,
                    ForceSeconds = r.ForceSeconds,
                    Trigger = r.Trigger,
                    DelayMs = r.DelayMs,
                    StealFocus = r.StealFocus,
                    ExcludeExeNames = r.ExcludeExeNames,
                };
            }
        }
    }

    public bool RemoveByExe(string exeName)
    {
        var removed = _rules.RemoveAll(r => MatchesExe(r.ExeName, exeName));
        return removed > 0;
    }

    public AppLayoutRule? FindByExe(string? exeName)
    {
        if (string.IsNullOrWhiteSpace(exeName))
        {
            return null;
        }

        var idx = FindIndexByExe(exeName);
        return idx >= 0 ? _rules[idx] : null;
    }

    private int FindIndexByExe(string exeName) =>
        _rules.FindIndex(r => MatchesExe(r.ExeName, exeName));

    private static bool MatchesExe(string a, string b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase)
        || string.Equals(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
}
