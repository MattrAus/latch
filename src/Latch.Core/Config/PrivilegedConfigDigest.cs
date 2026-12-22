using System.Security.Cryptography;
using System.Text;

namespace Latch.Core.Config;

/// <summary>
/// Stable digest of the settings an elevated Latch will act on: admin startup,
/// telemetry destination, launch rules, and custom shortcuts.
/// </summary>
public static class PrivilegedConfigDigest
{
    public static byte[] Compute(LatchConfig config)
    {
        var sb = new StringBuilder();
        sb.Append("v1\n");
        sb.Append(config.General?.AlwaysRunAsAdmin == true ? "admin=1\n" : "admin=0\n");
        sb.Append("endpoint=").Append(config.Telemetry?.EndpointUrl?.Trim() ?? "").Append('\n');

        var rules = config.AppRules ?? [];
        foreach (var rule in rules
                     .OrderBy(r => r.ExeName ?? "", StringComparer.OrdinalIgnoreCase)
                     .ThenBy(r => r.PresetName ?? "", StringComparer.OrdinalIgnoreCase)
                     .ThenBy(r => r.TargetZoneIndex ?? -1))
        {
            sb.Append(rule.Enabled ? '1' : '0').Append('|');
            sb.Append(rule.ExeName?.Trim() ?? "").Append('|');
            sb.Append(rule.ExePath?.Trim() ?? "").Append('|');
            sb.Append(rule.SnapMode?.Trim() ?? "").Append('|');
            sb.Append(rule.StealFocus ? '1' : '0').Append('|');
            sb.Append(rule.Trigger?.Trim() ?? "").Append('|');
            sb.Append(rule.ForceSeconds?.ToString() ?? "").Append('|');
            sb.Append(rule.TargetZoneIndex?.ToString() ?? "").Append('|');
            sb.Append(rule.PresetName?.Trim() ?? "").Append('|');
            sb.Append(rule.MonitorKey?.Trim() ?? "").Append('\n');
        }

        var shortcuts = config.Shortcuts ?? new Dictionary<string, HotkeyBindingDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in shortcuts.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append(pair.Key).Append('|');
            sb.Append(pair.Value?.Modifiers ?? 0).Append('|');
            sb.Append(pair.Value?.VirtualKey ?? 0).Append('\n');
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
    }
}
