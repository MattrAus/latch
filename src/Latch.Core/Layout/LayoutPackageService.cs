using Latch.Core.Config;
using Latch.Core.Presets;
using Latch.Core.Regions;

namespace Latch.Core.Layout;

public static class LayoutPackageService
{
    public static LatchLayoutPackage ExportCustomPresets(LayoutSession session)
    {
        var presets = session.Presets
            .Where(p => !string.IsNullOrWhiteSpace(p.Name) && !BuiltinPresets.IsBuiltinName(p.Name))
            .Select(PresetDto.FromLayout)
            .ToList();

        return new LatchLayoutPackage
        {
            ExportedAt = DateTime.UtcNow,
            Presets = presets,
        };
    }

    /// <summary>Merges package presets into the session, renaming on name collision.</summary>
    public static int ImportMerge(LayoutSession session, LatchLayoutPackage package)
    {
        if (package.Presets is not { Count: > 0 })
        {
            return 0;
        }

        var imported = 0;
        foreach (var dto in package.Presets)
        {
            var layout = dto.ToLayout();
            if (string.IsNullOrWhiteSpace(layout.Name))
            {
                continue;
            }

            if (session.FindPreset(layout.Name) is not null
                || BuiltinPresets.IsBuiltinName(layout.Name))
            {
                layout = new RegionLayout
                {
                    Name = session.NextUniquePresetName($"{layout.Name} (Imported)"),
                    Splits = layout.Splits,
                };
            }

            session.AddOrReplacePreset(layout);
            imported++;
        }

        return imported;
    }
}