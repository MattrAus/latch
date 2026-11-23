#if DEBUG
using System.IO;

namespace Latch.App.Services;

/// <summary>
/// Loads gitignored local env files in Debug builds so maintainers can set
/// <c>LATCH_GITHUB_TOKEN</c> for private update testing. Never used in Release packs.
/// </summary>
internal static class DebugEnvLoader
{
    private static bool _loaded;

    public static void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;

        try
        {
            foreach (var path in CandidatePaths())
            {
                if (File.Exists(path))
                {
                    ApplyFile(path);
                }
            }
        }
        catch
        {
            // Best-effort only; missing/unreadable .env must not break Debug runs.
        }
    }

    private static IEnumerable<string> CandidatePaths()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
        {
            yield return Path.Combine(appData, "Latch", ".env.development");
            yield return Path.Combine(appData, "Latch", ".env");
        }

        var baseDir = AppContext.BaseDirectory;
        yield return Path.Combine(baseDir, ".env.local");
        yield return Path.Combine(baseDir, ".env");

        // Walk up from bin/… toward the repo for a developer checkout .env
        var dir = new DirectoryInfo(baseDir);
        for (var i = 0; i < 6 && dir is not null; i++, dir = dir.Parent)
        {
            yield return Path.Combine(dir.FullName, ".env.local");
            yield return Path.Combine(dir.FullName, ".env");
        }
    }

    private static void ApplyFile(string path)
    {
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || !line.Contains('='))
            {
                continue;
            }

            var eq = line.IndexOf('=');
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim().Trim('"').Trim('\'');
            if (key.Length == 0)
            {
                continue;
            }

            // Do not override an explicitly set process env var.
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
            {
                continue;
            }

            Environment.SetEnvironmentVariable(key, value);
        }
    }
}
#endif
