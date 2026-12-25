using System.Reflection;
using Latch.Core.Config;

namespace Latch.App.Services;

internal static class AppVersion
{
    public const string Unknown = "0.0.0";

    public static string Current { get; } = Resolve(typeof(AppVersion).Assembly);

    public static string Resolve(Assembly assembly)
    {
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plus = informational.IndexOf('+');
            return plus >= 0 ? informational[..plus] : informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? Unknown;
    }

    public static bool IsPrerelease(string? version) =>
        UpdateChannelPolicy.IsPrereleaseVersion(version);
}
