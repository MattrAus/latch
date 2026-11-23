using System.Reflection;
using Latch.App.Native;
using Latch.Core.Config;

namespace Latch.App.Services;

internal static class LatchSupportLinks
{
    public const string DefaultSponsorUrl = "https://github.com/sponsors/MattrAus";
    public const string DefaultRepoUrl = "https://github.com/MattrAus/latch";

    public static string ResolveSponsorUrl(GeneralSettingsDto? general)
    {
        var custom = general?.DonateUrl?.Trim();
        if (!string.IsNullOrEmpty(custom)
            && Uri.TryCreate(custom, UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return custom;
        }

        return DefaultSponsorUrl;
    }

    public static string ResolveSponsorLabel(GeneralSettingsDto? general)
    {
        var label = general?.DonateLabel?.Trim();
        return string.IsNullOrEmpty(label) ? "Sponsor Latch" : label;
    }

    public static string ResolveRepoBaseUrl(LatchUpdateService? updates)
    {
        var candidate = updates?.EffectiveGitHubRepoUrl?.Trim();
        if (LatchUpdateService.IsValidGitHubRepoUrl(candidate))
        {
            return candidate!.TrimEnd('/');
        }

        return DefaultRepoUrl;
    }

    public static string BuildSupportGuideUrl(LatchUpdateService? updates) =>
        $"{ResolveRepoBaseUrl(updates)}/blob/main/.github/SUPPORT.md";

    public static string BuildFeatureRequestUrl(LatchUpdateService? updates) =>
        $"{ResolveRepoBaseUrl(updates)}/issues/new?template=feature_request.yml";

    public static string BuildBugReportUrl(
        LatchUpdateService? updates,
        MonitorService? monitorService,
        string? appVersion = null)
    {
        var repoBase = ResolveRepoBaseUrl(updates);
        var version = string.IsNullOrWhiteSpace(appVersion)
            ? $"v{ResolveAssemblyVersion()}"
            : (appVersion.StartsWith('v') ? appVersion : $"v{appVersion}");
        var os = $"Windows NT {Environment.OSVersion.Version}";
        var privilege = Elevation.IsCurrentProcessElevated() ? "Administrator" : "Standard";

        var query = new List<string>
        {
            "template=bug_report.yml",
            $"version={Uri.EscapeDataString(version)}",
            $"windows={Uri.EscapeDataString(os)}",
            $"privilege={Uri.EscapeDataString(privilege)}",
        };

        if (monitorService is not null)
        {
            try
            {
                var monitors = monitorService.GetMonitors();
                if (monitors.Count > 0)
                {
                    var summary = string.Join(
                        "; ",
                        monitors.Select((m, i) =>
                            $"{i + 1}: {(int)Math.Round(m.Bounds.Width)}x{(int)Math.Round(m.Bounds.Height)}{(m.IsPrimary ? " (Primary)" : "")}"));
                    query.Add($"monitors={Uri.EscapeDataString(summary)}");
                }
            }
            catch
            {
                // Monitor enumeration is optional context for bug reports.
            }
        }

        return $"{repoBase}/issues/new?{string.Join("&", query)}";
    }

    private static string ResolveAssemblyVersion()
    {
        var assembly = typeof(LatchSupportLinks).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plus = informational.IndexOf('+');
            return plus >= 0 ? informational[..plus] : informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.1.0";
    }
}
