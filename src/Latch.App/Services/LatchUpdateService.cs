using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Latch.Core.Config;
using Velopack;
using Velopack.Sources;

namespace Latch.App.Services;

public sealed record UpdateStageResult(bool Staged, string? ReadyVersion, string Message);

public sealed class LatchUpdateService
{
    private static readonly HttpClient GitHubHttp = CreateGitHubHttpClient();

    private readonly ConfigService _config;
    private readonly object _gate = new();
    private UpdateInfo? _pendingUpdate;
    private VelopackAsset? _stagedAsset;
    private string? _githubReleaseNotes;
    private string? _githubReleaseNotesVersion;
    private bool _checkInProgress;
    private bool _downloadInProgress;
    private int? _downloadProgress;
    private string? _lastCheckMessage;
    private bool _syncedLocalPending;

    public LatchUpdateService(ConfigService config)
    {
        _config = config;
    }

    public bool CheckOnStartup => _config.LoadOrCreateDefault().Updates?.CheckOnStartup ?? false;

    public bool ReceiveBetaUpdates => _config.LoadOrCreateDefault().Updates?.ReceiveBetaUpdates ?? false;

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

    public bool PendingIsDowngrade
    {
        get
        {
            lock (_gate)
            {
                return _pendingUpdate?.IsDowngrade == true;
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
                var notes = !string.IsNullOrWhiteSpace(_githubReleaseNotes)
                    ? _githubReleaseNotes
                    : (_stagedAsset?.NotesMarkdown
                       ?? _pendingUpdate?.TargetFullRelease.NotesMarkdown);
                return string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            }
        }
    }

    public UpdateManager CreateManager()
    {
        // Release/public builds: no token (GitHub public Releases).
        // Debug only: optional LATCH_GITHUB_TOKEN for private pre-release testing.
        string? token = null;
#if DEBUG
        token = ReadDebugGitHubToken();
#endif
        IUpdateSource source = new GithubSource(
            LatchSupportLinks.RepoUrl,
            accessToken: token,
            prerelease: ShouldIncludePrereleaseUpdates());
        var options = new UpdateOptions
        {
            AllowVersionDowngrade = ShouldAllowVersionDowngrade(),
        };
        return new UpdateManager(source, options);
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
            var mgr = CreateManager();
            if (!mgr.IsInstalled)
            {
                return;
            }

            var pending = FilterEligibleStagedAsset(mgr.UpdatePendingRestart);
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
        var mgr = CreateManager();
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
            var localPending = FilterEligibleStagedAsset(mgr.UpdatePendingRestart);
            var notesTargetVersion = update?.TargetFullRelease.Version.ToString()
                                     ?? localPending?.Version.ToString();
            string? fetchedNotes = null;
            if (!string.IsNullOrWhiteSpace(notesTargetVersion))
            {
                fetchedNotes = await TryFetchGitHubReleaseNotesAsync(
                        notesTargetVersion,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            lock (_gate)
            {
                _pendingUpdate = update;
                if (update is null)
                {
                    if (localPending is not null)
                    {
                        _stagedAsset = localPending;
                        if (fetchedNotes is not null)
                        {
                            _githubReleaseNotes = fetchedNotes;
                            _githubReleaseNotesVersion = localPending.Version.ToString();
                        }

                        _lastCheckMessage = $"Latch v{localPending.Version} is installed — restart to finish updating.";
                        return _lastCheckMessage;
                    }

                    _stagedAsset = null;
                    _githubReleaseNotes = null;
                    _githubReleaseNotesVersion = null;
                    _lastCheckMessage = "You're on the latest release.";
                    return _lastCheckMessage;
                }

                var targetVersion = update.TargetFullRelease.Version;
                if (fetchedNotes is not null)
                {
                    _githubReleaseNotes = fetchedNotes;
                    _githubReleaseNotesVersion = targetVersion.ToString();
                }
                else if (!string.Equals(_githubReleaseNotesVersion, targetVersion.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    _githubReleaseNotes = null;
                    _githubReleaseNotesVersion = null;
                }

                var stagedForTarget = localPending is not null && localPending.Version == targetVersion
                    ? localPending
                    : (_stagedAsset is not null && _stagedAsset.Version == targetVersion && IsEligibleStagedAsset(_stagedAsset)
                        ? _stagedAsset
                        : null);
                if (stagedForTarget is not null)
                {
                    _stagedAsset = stagedForTarget;
                    _downloadProgress = 100;
                    _lastCheckMessage = update.IsDowngrade
                        ? $"Latch v{targetVersion} is ready. Restart to return to stable."
                        : $"Latch v{targetVersion} is installed. Restart to finish updating.";
                    return _lastCheckMessage;
                }

                _stagedAsset = null;
                _downloadProgress = null;
                _lastCheckMessage = update.IsDowngrade
                    ? $"Return to stable available: v{targetVersion}"
                    : $"Update available: v{targetVersion}";
                return _lastCheckMessage;
            }
        }
        catch (Exception ex)
        {
            var message = FormatUpdateCheckError(ex);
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
    /// Unauthenticated GitHub Release checks 404 while <c>MattrAus/latch</c> is private.
    /// Treat that as an expected pre-public state, not a user-facing failure.
    /// </summary>
    internal const string PrivateFeedUnavailableMessage =
        "Updates aren't public yet. Latch will check GitHub Releases after the first full public release.";

    internal static bool IsExpectedUnavailableFeed(string? message) =>
        !string.IsNullOrWhiteSpace(message)
        && message.StartsWith("Updates aren't public yet", StringComparison.OrdinalIgnoreCase);

    private static string FormatUpdateCheckError(Exception ex)
    {
        var raw = ex.Message ?? string.Empty;
        if (IsPrivateOrMissingReleaseFeed(ex, raw))
        {
            return PrivateFeedUnavailableMessage;
        }

        if (ex is HttpRequestException httpEx)
        {
            if (httpEx.StatusCode is System.Net.HttpStatusCode.TooManyRequests
                || raw.Contains("429", StringComparison.Ordinal))
            {
                return "Update check failed — GitHub rate limit reached. Try again shortly.";
            }

            if (httpEx.StatusCode == System.Net.HttpStatusCode.Forbidden
                || raw.Contains("403", StringComparison.Ordinal))
            {
                return "Update check failed — GitHub rate limit reached. Try again shortly.";
            }

            return "Update check failed — couldn't reach GitHub Releases. Check your connection.";
        }

        if (ex is TaskCanceledException)
        {
            return "Update check failed — request timed out. Check your connection.";
        }

        return "Update check failed — couldn't check for updates right now.";
    }

    private static bool IsPrivateOrMissingReleaseFeed(Exception ex, string raw)
    {
        if (ex is HttpRequestException httpEx
            && (httpEx.StatusCode == System.Net.HttpStatusCode.NotFound
                || httpEx.StatusCode == System.Net.HttpStatusCode.Unauthorized))
        {
            return true;
        }

        return raw.Contains("404", StringComparison.Ordinal)
               || raw.Contains("401", StringComparison.Ordinal);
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

        var mgr = CreateManager();
        if (!mgr.IsInstalled)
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

            var staged = mgr.UpdatePendingRestart is { } pending
                         && pending.Version == update.TargetFullRelease.Version
                ? pending
                : update.TargetFullRelease;
            var message = update.IsDowngrade
                ? $"Latch v{version} is ready. Restart to return to stable."
                : $"Latch v{version} is installed. Restart to finish updating.";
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
        var mgr = CreateManager();
        if (!mgr.IsInstalled)
        {
            errorMessage = "Updates are only available for Velopack-installed builds.";
            return false;
        }

        VelopackAsset? toApply;
        lock (_gate)
        {
            toApply = FilterEligibleStagedAsset(_stagedAsset)
                      ?? FilterEligibleStagedAsset(mgr.UpdatePendingRestart);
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

    public async Task EnsureReleaseNotesAsync(CancellationToken cancellationToken = default)
    {
        string? version;
        lock (_gate)
        {
            version = _stagedAsset?.Version.ToString()
                      ?? _pendingUpdate?.TargetFullRelease.Version.ToString();
            if (string.IsNullOrWhiteSpace(version)
                || (string.Equals(_githubReleaseNotesVersion, version, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(_githubReleaseNotes)))
            {
                return;
            }
        }

        var fetched = await TryFetchGitHubReleaseNotesAsync(version, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(fetched))
        {
            return;
        }

        lock (_gate)
        {
            var currentVersion = _stagedAsset?.Version.ToString()
                                 ?? _pendingUpdate?.TargetFullRelease.Version.ToString();
            if (string.Equals(currentVersion, version, StringComparison.OrdinalIgnoreCase))
            {
                _githubReleaseNotes = fetched;
                _githubReleaseNotesVersion = version;
            }
        }
    }

    public bool UpdateSettings(bool checkOnStartup, bool receiveBetaUpdates)
    {
        var prior = _config.LoadOrCreateDefault().Updates ?? new UpdatesSettingsDto();
        var channelChanged = prior.ReceiveBetaUpdates != receiveBetaUpdates;

        _config.UpdateSettings(s =>
        {
            s.CheckOnStartup = checkOnStartup;
            s.ReceiveBetaUpdates = receiveBetaUpdates;
        });

        if (channelChanged)
        {
            ClearPendingUpdateState();
        }

        return channelChanged;
    }

    private void ClearPendingUpdateState()
    {
        lock (_gate)
        {
            if (_downloadInProgress)
            {
                return;
            }

            _pendingUpdate = null;
            _stagedAsset = null;
            _downloadProgress = null;
            _githubReleaseNotes = null;
            _githubReleaseNotesVersion = null;
            _lastCheckMessage = "Update channel changed. Checking for updates…";
        }
    }

    private static HttpClient CreateGitHubHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(8),
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Latch", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        return client;
    }

    private static async Task<string?> TryFetchGitHubReleaseNotesAsync(
        string version,
        CancellationToken cancellationToken)
    {
        var trimmed = version.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        string? token = null;
#if DEBUG
        token = ReadDebugGitHubToken();
#endif
        var vTag = trimmed.StartsWith('v') ? trimmed : $"v{trimmed}";
        var candidateTags = string.Equals(vTag, trimmed, StringComparison.Ordinal)
            ? new[] { vTag }
            : new[] { vTag, trimmed };

        foreach (var tag in candidateTags)
        {
            try
            {
                var url = $"https://api.github.com/repos/MattrAus/latch/releases/tags/{Uri.EscapeDataString(tag)}";
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                if (!string.IsNullOrEmpty(token))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                }

                using var resp = await GitHubHttp.SendAsync(req, cancellationToken).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    continue;
                }

                await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (doc.RootElement.TryGetProperty("body", out var bodyEl)
                    && bodyEl.ValueKind == JsonValueKind.String)
                {
                    var body = bodyEl.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        return body;
                    }
                }

                return null;
            }
            catch
            {
                // Best-effort release notes enrichment; never fail update checks.
            }
        }

        return null;
    }

#if DEBUG
    private static string? ReadDebugGitHubToken()
    {
        DebugEnvLoader.EnsureLoaded();
        var token = Environment.GetEnvironmentVariable("LATCH_GITHUB_TOKEN")?.Trim();
        return string.IsNullOrEmpty(token) ? null : token;
    }
#endif

    private bool ShouldIncludePrereleaseUpdates() =>
        UpdateChannelPolicy.ShouldIncludePrereleases(ReceiveBetaUpdates);

    private bool ShouldAllowVersionDowngrade() =>
        UpdateChannelPolicy.ShouldAllowVersionDowngrade(ReceiveBetaUpdates, AppVersion.Current);

    private bool IsEligibleStagedAsset(VelopackAsset? asset) =>
        asset is not null
        && UpdateChannelPolicy.IsEligibleStagedVersion(ReceiveBetaUpdates, asset.Version.ToString());

    private VelopackAsset? FilterEligibleStagedAsset(VelopackAsset? asset) =>
        IsEligibleStagedAsset(asset) ? asset : null;
}
