namespace Latch.Core.Recipes;

/// <summary>Saved snapshot of which apps occupy which zones (ultrawide coding + Discord setups).</summary>
public sealed class WorkspaceProfile
{
    public required string Name { get; init; }

    public IReadOnlyList<WorkspacePlacement> Placements { get; init; } = Array.Empty<WorkspacePlacement>();
}

public sealed class WorkspacePlacement
{
    public required string ExeName { get; init; }

    public string? MonitorKey { get; init; }

    public int ZoneIndex { get; init; }

    public string? PresetName { get; init; }
}

public sealed class WorkspaceProfileStore
{
    private readonly List<WorkspaceProfile> _profiles = [];

    public IReadOnlyList<WorkspaceProfile> Profiles => _profiles;

    public void ReplaceAll(IEnumerable<WorkspaceProfile> profiles)
    {
        _profiles.Clear();
        _profiles.AddRange(profiles);
    }

    public void Upsert(WorkspaceProfile profile)
    {
        var idx = _profiles.FindIndex(p =>
            string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            _profiles[idx] = profile;
        }
        else
        {
            _profiles.Add(profile);
        }
    }

    public bool Remove(string name) =>
        _profiles.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;

    public WorkspaceProfile? Find(string name) =>
        _profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
}
