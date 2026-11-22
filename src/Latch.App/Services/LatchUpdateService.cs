using System.Reflection;
using Latch.Core.Config;
using Velopack;
using Velopack.Sources;

namespace Latch.App.Services;

public sealed class LatchUpdateService
{
    private readonly ConfigService _config;
    private readonly GitHubTokenStore _tokenStore;
    private readonly object _gate = new();
    private UpdateInfo? _pendingUpdate;
    private bool _checkInProgress;
    private string? _lastCheckMessage;

    public LatchUpdateService(ConfigService config, GitHubTokenStore tokenStore)
    {
        _config = config;
        _tokenStore = tokenStore;
    }

    public string DefaultGitHubRepoUrl => UpdateBuildDefaults.GitHubRepoUrl;

    public string EffectiveGitHubRepoUrl =>
        string.IsNullOrWhiteSpace(_config.LoadOrCreateDefault().Updates?.GitHubRepoUrl)
            ? DefaultGitHubRepoUrl
            : _config.LoadOrCreateDefault().Updates!.GitHubRepoUrl!.Trim();

    public bool HasGitHubToken => _tokenStore.HasToken;

    public bool CheckOnStartup => _config.LoadOrCreateDefault().Updates?.CheckOnStartup ?? false;

    public bool CheckInProgress
    {
        get
        {
            lock (_gate)
            {
                return _checkInProgress;
            }
        }
    }

    public string? LastCheckMessage
    {
        get
        {
            lock (_gate)
            {
                return _lastCheckMessage;
            }
        }
    }

    public string? PendingVersion
    {
        get
        {
            lock (_gate)
            {
                return _pendingUpdate?.TargetFullRelease.Version.ToString();
            }
        }
    }

    public static bool IsValidGitHubRepoUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || url.Contains("YOUR_GITHUB_USER", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 2;
    }

    public UpdateManager? TryCreateManager()
    {
        var repoUrl = EffectiveGitHubRepoUrl;
        if (!IsValidGitHubRepoUrl(repoUrl))
        {
            return null;
        }

        var token = _tokenStore.Read();
        IUpdateSource source = new GithubSource(repoUrl, accessToken: token, prerelease: ShouldIncludePrereleaseUpdates());
        return new UpdateManager(source);
    }

    public async Task<string> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        var mgr = TryCreateManager();
        if (mgr is null)
        {
            return "Set your GitHub repo URL in About → Updates (or rebuild with LatchGitHubRepoUrl).";
        }

        if (!mgr.IsInstalled)
        {
            return "Install Latch with the Velopack setup exe to enable in-app updates.";
        }

        lock (_gate)
        {
            _checkInProgress = true;
            _lastCheckMessage = "Checking for updates…";
        }

        try
        {
            var update = await mgr.CheckForUpdatesAsync().ConfigureAwait(false);
            lock (_gate)
            {
                _pendingUpdate = update;
                if (update is null)
                {
                    _lastCheckMessage = "You're on the latest release.";
                    return _lastCheckMessage;
                }

                var version = update.TargetFullRelease.Version.ToString();
                _lastCheckMessage = $"Update available: v{version}";
                return _lastCheckMessage;
            }
        }
        catch (Exception ex)
        {
            var hint = ex.Message.Contains("rate limit", StringComparison.OrdinalIgnoreCase)
                ? " Add a GitHub PAT in About → Updates (private repos require one)."
                : "";
            var message = $"Update check failed: {ex.Message}{hint}";
            lock (_gate)
            {
                _lastCheckMessage = message;
                return message;
            }
        }
        finally
        {
            lock (_gate)
            {
                _checkInProgress = false;
            }
        }
    }

    public async Task<string> DownloadAndApplyAsync(CancellationToken cancellationToken = default)
    {
        UpdateInfo? update;
        lock (_gate)
        {
            update = _pendingUpdate;
        }

        if (update is null)
        {
            return "No pending update — check for updates first.";
        }

        var mgr = TryCreateManager();
        if (mgr is null || !mgr.IsInstalled)
        {
            return "Updates are only available for Velopack-installed builds.";
        }

        lock (_gate)
        {
            _checkInProgress = true;
            _lastCheckMessage = "Downloading update…";
        }

        try
        {
            await mgr.DownloadUpdatesAsync(update, progress: null, cancelToken: cancellationToken)
                .ConfigureAwait(false);
            lock (_gate)
            {
                _lastCheckMessage = "Installing update and restarting…";
            }

            mgr.ApplyUpdatesAndRestart(update);
            return _lastCheckMessage ?? "Restarting…";
        }
        catch (Exception ex)
        {
            var message = $"Update failed: {ex.Message}";
            lock (_gate)
            {
                _lastCheckMessage = message;
                return message;
            }
        }
        finally
        {
            lock (_gate)
            {
                _checkInProgress = false;
            }
        }
    }

    public void UpdateSettings(string? gitHubRepoUrl, bool checkOnStartup)
    {
        _config.UpdateSettings(s =>
        {
            s.GitHubRepoUrl = string.IsNullOrWhiteSpace(gitHubRepoUrl) ? null : gitHubRepoUrl.Trim();
            s.CheckOnStartup = checkOnStartup;
        });
    }

    private static bool ShouldIncludePrereleaseUpdates()
    {
        var assembly = typeof(LatchUpdateService).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plus = informational.IndexOf('+');
            if (plus >= 0)
            {
                informational = informational[..plus];
            }

            if (informational.Contains("alpha", StringComparison.OrdinalIgnoreCase)
                || informational.Contains("beta", StringComparison.OrdinalIgnoreCase)
                || informational.Contains("rc", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return assembly.GetName().Version?.Major == 0;
    }
}

internal static class UpdateBuildDefaults
{
    internal static string GitHubRepoUrl => ReadMetadata("LatchGitHubRepo")
                                            ?? "https://github.com/MattrAus/latch";

    internal static string PackId => ReadMetadata("VelopackPackId") ?? "Latch";

    private static string? ReadMetadata(string key)
    {
        var assembly = typeof(UpdateBuildDefaults).Assembly;
        return assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.Ordinal))
            ?.Value;
    }
}