using System.Reflection;
using Latch.App.Native;

namespace Latch.App.Services;

internal static class LatchSupportLinks
{
    public const string RepoUrl = "https://github.com/MattrAus/latch";
    public const string SponsorUrl = "https://github.com/sponsors/MattrAus";
    public const string LicenseUrl = $"{RepoUrl}/blob/main/LICENSE";
    public const string PrivacyUrl = $"{RepoUrl}/blob/main/docs/PRIVACY.md";
    public const string SupportGuideUrl = $"{RepoUrl}/blob/main/.github/SUPPORT.md";
    public const string FeatureRequestUrl = $"{RepoUrl}/issues/new?template=feature_request.yml";

    public static string BuildReleaseTagUrl(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return $"{RepoUrl}/releases";
        }

        var trimmed = version.Trim();
        var tag = trimmed.StartsWith('v') ? trimmed : $"v{trimmed}";
        return $"{RepoUrl}/releases/tag/{Uri.EscapeDataString(tag)}";
    }

    public static bool IsAllowedRepoHttpsUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
               && string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
               && (uri.AbsolutePath.Equals("/MattrAus/latch", StringComparison.OrdinalIgnoreCase)
                   || uri.AbsolutePath.StartsWith("/MattrAus/latch/", StringComparison.OrdinalIgnoreCase));
    }

    public static string BuildBugReportUrl(
        MonitorService? monitorService,
        string? appVersion = null)
    {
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

        return $"{RepoUrl}/issues/new?{string.Join("&", query)}";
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

        return assembly.GetName().Version?.ToString(3) ?? "0.1.3";
    }
}
