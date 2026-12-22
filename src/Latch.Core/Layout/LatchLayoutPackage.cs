using Latch.Core.Config;

namespace Latch.Core.Layout;

public sealed class LatchLayoutPackage
{
    public string Schema { get; set; } = "latch-layout/v1";

    public DateTime ExportedAt { get; set; } = DateTime.UtcNow;

    public List<PresetDto> Presets { get; set; } = [];
}