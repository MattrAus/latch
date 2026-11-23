using System.Reflection;
using Latch.Core.Config;
using Velopack;
using Velopack.Sources;

namespace Latch.App.Services;

public sealed record UpdateStageResult(bool Staged, string? ReadyVersion, string Message);

public sealed class LatchUpdateService
{
    private readonly ConfigService _config;
    private readonly object _gate = new();
    private UpdateInfo? _pendingUpdate;
    private VelopackAsset? _stagedAsset;
    private bool _checkInProgress;
    private bool _downloadInProgress;
    private int? _downloadProgress;
    private string? _lastCheckMessage;
    private bool _syncedLocalPending;

    public LatchUpdateService(ConfigService config)
    {
        _config = config;
    }

    public string DefaultGitHubRepoUrl => UpdateBuildDefaults.GitHubRepoUrl;

    public string EffectiveGitHubRepoUrl =>
        string.IsNullOrWhiteSpace(_config.LoadOrCreateDefault().Updates?.GitHubRepoUrl)
            ? DefaultGitHubRepoUrl
            : _config.LoadOrCreateDefault().Updates!.GitHubRepoUrl!.Trim();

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

    public bool DownloadInProgress
    {
        get
        {
            lock (_gate)
            {
                return _downloadInProgress;
            }
        }
    }

    public int? DownloadProgress
    {
        get
        {
            lock (_gate)
            {
                return _downloadProgress;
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

    public string? ReadyToRestartVersion
    {
        get
        {
            lock (_gate)
            {
                return _stagedAsset?.Version.ToString();
            }
        }
    }

    public long? PendingSizeBytes
    {
        get
        {
            lock (_gate)
            {
                if (_pendingUpdate is null)
                {
                    return _stagedAsset is { Size: > 0 } staged ? staged.Size : null;
                }

                if (!_pendingUpdate.IsDowngrade
                    && _pendingUpdate.DeltasToTarget is { Length: > 0 } deltas)
                {
                    var deltaSum = deltas.Sum(d => d.Size);
                    if (deltaSum > 0)
                    {
                        return deltaSum;
                    }
                }

                var fullSize = _pendingUpdate.TargetFullRelease.Size;
                return fullSize > 0 ? fullSize : null;
            }
        }
    }

    public string? ReleaseNotes
    {
        get
        {
            lock (_gate)
            {
                var notes = _stagedAsset?.NotesMarkdown
                            ?? _pendingUpdate?.TargetFullRelease.NotesMarkdown;
                return string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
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

        // Release/public builds: no token (GitHub public Releases).
        // Debug only: optional LATCH_GITHUB_TOKEN for private pre-release testing.
        string? token = null;
#if DEBUG
        token = ReadDebugGitHubToken();
#endif
        IUpdateSource source = new GithubSource(
            repoUrl,
            accessToken: token,
            prerelease: ShouldIncludePrereleaseUpdates());
        return new UpdateManager(source);
    }

    /// <summary>
    /// Checks local Velopack staging folder (no network) to see if an update was already downloaded
    /// and is awaiting an app restart.
    /// </summary>
    public void SyncLocalPendingRestart()
    {
        lock (_gate)
        {
            if (_syncedLocalPending)
            {
                return;
            }

            _syncedLocalPending = true;
        }

        try
        {
            var mgr = TryCreateManager();
            if (mgr is null || !mgr.IsInstalled)
            {
                return;
            }

            var pending = mgr.UpdatePendingRestart;
            if (pending is null)
            {
                return;
            }

            lock (_gate)
            {
                _stagedAsset ??= pending;
                _lastCheckMessage ??= $"Latch v{pending.Version} is installed — restart to finish updating.";
            }
        }
        catch
        {
            // Ignore local staging probe errors.
        }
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
            if (_checkInProgress || _downloadInProgress)
            {
                return _lastCheckMessage ?? "Update already in progress…";
            }

            _checkInProgress = true;
            _lastCheckMessage = "Checking for updates…";
        }

        try
        {
            var update = await mgr.CheckForUpdatesAsync().ConfigureAwait(false);
            var localPending = mgr.UpdatePendingRestart;

            lock (_gate)
            {
                _pendingUpdate = update;
                if (update is null)
                {
                    if (localPending is not null)
                    {
                        _stagedAsset = localPending;
                        _lastCheckMessage = $"Latch v{localPending.Version} is installed — restart to finish updating.";
                        return _lastCheckMessage;
                    }

                    _stagedAsset = null;
                    _lastCheckMessage = "You're on the latest release.";
                    return _lastCheckMessage;
                }

                var targetVersion = update.TargetFullRelease.Version;
                if (localPending is not null && localPending.Version == targetVersion)
                {
                    _stagedAsset = localPending;
                    _downloadProgress = 100;
                    _lastCheckMessage = $"Latch v{targetVersion} is installed — restart to finish updating.";
                    return _lastCheckMessage;
                }

                _stagedAsset = null;
                _downloadProgress = null;
                _lastCheckMessage = $"Update available: v{targetVersion}";
                return _lastCheckMessage;
            }
        }
        catch (Exception ex)
        {
            var message = $"Update check failed: {ex.Message}";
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

    /// <summary>
    /// Downloads and stages the pending update in the background without closing Latch.
    /// Once staged, callers should prompt the user to confirm restarting via <see cref="TryScheduleRestartToApplyUpdate"/>.
    /// </summary>
    public async Task<UpdateStageResult> DownloadAndStageAsync(
        Action<int>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        UpdateInfo? update;
        VelopackAsset? existingStaged;
        lock (_gate)
        {
            if (_downloadInProgress)
            {
                return new UpdateStageResult(false, null, "Update download is already in progress.");
            }

            update = _pendingUpdate;
            existingStaged = _stagedAsset;
        }

        if (existingStaged is not null
            && (update is null || existingStaged.Version == update.TargetFullRelease.Version))
        {
            var readyVer = existingStaged.Version.ToString();
            return new UpdateStageResult(
                true,
                readyVer,
                $"Latch v{readyVer} is installed — restart to finish updating.");
        }

        if (update is null)
        {
            return new UpdateStageResult(false, null, "No pending update — check for updates first.");
        }

        var mgr = TryCreateManager();
        if (mgr is null || !mgr.IsInstalled)
        {
            return new UpdateStageResult(false, null, "Updates are only available for Velopack-installed builds.");
        }

        var version = update.TargetFullRelease.Version.ToString();
        lock (_gate)
        {
            _downloadInProgress = true;
            _downloadProgress = 0;
            _lastCheckMessage = $"Downloading Latch v{version}…";
        }

        onProgress?.Invoke(0);

        try
        {
            await mgr.DownloadUpdatesAsync(
                    update,
                    progress: p =>
                    {
                        var clamped = Math.Clamp(p, 0, 100);
                        lock (_gate)
                        {
                            _downloadProgress = clamped;
                            _lastCheckMessage = clamped >= 100
                                ? $"Staging Latch v{version}…"
                                : $"Downloading Latch v{version}… {clamped}%";
                        }

                        onProgress?.Invoke(clamped);
                    },
                    cancelToken: cancellationToken)
                .ConfigureAwait(false);

            var staged = mgr.UpdatePendingRestart ?? update.TargetFullRelease;
            var message = $"Latch v{version} is installed — restart to finish updating.";
            lock (_gate)
            {
                _stagedAsset = staged;
                _downloadProgress = 100;
                _lastCheckMessage = message;
            }

            onProgress?.Invoke(100);
            return new UpdateStageResult(true, version, message);
        }
        catch (Exception ex)
        {
            var message = $"Update failed: {ex.Message}";
            lock (_gate)
            {
                _downloadProgress = null;
                _lastCheckMessage = message;
            }

            return new UpdateStageResult(false, null, message);
        }
        finally
        {
            lock (_gate)
            {
                _downloadInProgress = false;
            }
        }
    }

    public bool TryScheduleRestartToApplyUpdate(out string errorMessage)
    {
        errorMessage = "";
        var mgr = TryCreateManager();
        if (mgr is null || !mgr.IsInstalled)
        {
            errorMessage = "Updates are only available for Velopack-installed builds.";
            return false;
        }

        VelopackAsset? toApply;
        lock (_gate)
        {
            toApply = _stagedAsset ?? mgr.UpdatePendingRestart;
            if (toApply is not null)
            {
                _lastCheckMessage = $"Restarting into Latch v{toApply.Version}…";
            }
        }

        if (toApply is null)
        {
            errorMessage = "No installed update is waiting to be applied.";
            return false;
        }

        try
        {
            mgr.WaitExitThenApplyUpdates(toApply, silent: true, restart: true, restartArgs: []);
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Could not launch updater: {ex.Message}";
            lock (_gate)
            {
                _lastCheckMessage = errorMessage;
            }

            return false;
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

#if DEBUG
    private static string? ReadDebugGitHubToken()
    {
        DebugEnvLoader.EnsureLoaded();
        var token = Environment.GetEnvironmentVariable("LATCH_GITHUB_TOKEN")?.Trim();
        return string.IsNullOrEmpty(token) ? null : token;
    }
#endif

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
