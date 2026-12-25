namespace Latch.Core.Config;

/// <summary>
/// Pure channel selection rules for stable vs. opt-in beta updates and returning to stable from a pre-release build.
/// </summary>
public static class UpdateChannelPolicy
{
    public static bool IsPrereleaseVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return false;
        }

        return version.Contains("alpha", StringComparison.OrdinalIgnoreCase)
               || version.Contains("beta", StringComparison.OrdinalIgnoreCase)
               || version.Contains("rc", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Only query GitHub pre-releases when the user opted in. When opted out, always query full releases so
    /// a user running a beta build can discover the latest stable release and return to it.
    /// </summary>
    public static bool ShouldIncludePrereleases(bool receiveBetaUpdates) => receiveBetaUpdates;

    /// <summary>
    /// Allow Velopack version downgrades only when leaving a pre-release build for the stable channel.
    /// </summary>
    public static bool ShouldAllowVersionDowngrade(bool receiveBetaUpdates, string? currentVersion) =>
        !receiveBetaUpdates && IsPrereleaseVersion(currentVersion);

    /// <summary>
    /// Ignore locally staged pre-release packages once the user turns beta updates off.
    /// </summary>
    public static bool IsEligibleStagedVersion(bool receiveBetaUpdates, string? stagedVersion) =>
        !string.IsNullOrWhiteSpace(stagedVersion)
        && (receiveBetaUpdates || !IsPrereleaseVersion(stagedVersion));
}
