using System.IO;

namespace Latch.App.Services;

/// <summary>
/// Legacy cleanup only. User-facing GitHub PAT storage was removed for public releases.
/// Debug private-update testing uses <c>LATCH_GITHUB_TOKEN</c> via <see cref="LatchUpdateService"/>.
/// </summary>
internal static class GitHubTokenStore
{
    public static void DeleteLegacyTokenFileIfPresent()
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Latch");
            var tokenPath = Path.Combine(dir, "github-release-token.dat");
            if (File.Exists(tokenPath))
            {
                File.Delete(tokenPath);
            }
        }
        catch
        {
            // Best-effort migration cleanup.
        }
    }
}
