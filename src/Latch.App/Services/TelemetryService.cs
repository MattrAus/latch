using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Latch.App.Native;
using Latch.Core.Config;
using Latch.Core.Layout;
using Latch.Core.Recipes;

namespace Latch.App.Services;

/// <summary>
/// Strictly anonymous, consent-gated first-party telemetry client.
/// Never transmits anything until FirstRunCompleted == true AND Telemetry.Enabled == true.
/// Turning off telemetry immediately deletes the random InstallId from disk
/// and asks the telemetry Worker to drop that install's stored rows.
/// </summary>
public sealed class TelemetryService : IDisposable
{
    public const string PreviewPlaceholderInstallId = "00000000-0000-4000-8000-000000000000";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(5),
    };

    private static readonly JsonSerializerOptions CompactJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly JsonSerializerOptions IndentedJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private static readonly string AppVersion = ComputeAppVersion();
    private static readonly string CompiledDefaultEndpointUrl = ReadMetadata("LatchTelemetryUrl") ?? "";
    private static readonly string? CompiledIngestToken = ReadMetadata("LatchTelemetryIngestToken");
    private static readonly string OsArchitecture = RuntimeInformation.OSArchitecture.ToString();
    private static readonly int OsBuildNumber = Environment.OSVersion.Version.Build;

    private readonly ConfigService _config;
    private readonly MonitorService _monitors;
    private readonly LayoutSession _layouts;
    private readonly RecipeStore _recipes;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly System.Threading.Timer _heartbeatTimer;
    private PreviewCacheKey _cachedPreviewKey;
    private string? _cachedPreviewJson;
    private bool _sessionReported;
    private bool _disposed;

    public TelemetryService(
        ConfigService config,
        MonitorService monitors,
        LayoutSession layouts,
        RecipeStore recipes)
    {
        _config = config;
        _monitors = monitors;
        _layouts = layouts;
        _recipes = recipes;
        _heartbeatTimer = new System.Threading.Timer(OnHeartbeatTimerElapsed, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public bool IsEnabled => _config.Telemetry.Enabled;

    public string DefaultEndpointUrl => CompiledDefaultEndpointUrl;

    public string EffectiveEndpointUrl =>
        TelemetryEndpointPolicy.Resolve(_config.Telemetry.EndpointUrl, CompiledDefaultEndpointUrl);

    public void SetConsent(bool enabled)
    {
        string? forgetInstallId = null;
        _config.UpdateTelemetry(t =>
        {
            t.Enabled = enabled;
            if (enabled)
            {
                if (!Guid.TryParse(t.InstallId, out _))
                {
                    t.InstallId = Guid.NewGuid().ToString("D");
                }
            }
            else
            {
                if (Guid.TryParse(t.InstallId, out _))
                {
                    forgetInstallId = t.InstallId;
                }

                t.InstallId = null;
                t.LastReportedVersion = null;
            }
        });

        if (!enabled)
        {
            lock (_gate)
            {
                _heartbeatTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }

            if (forgetInstallId is not null)
            {
                _ = ForgetInstallSafeAsync(forgetInstallId);
            }
        }
    }

    public string BuildPreviewJson()
    {
        var snapshot = CaptureSnapshot();
        var installId = _config.Telemetry.InstallId ?? PreviewPlaceholderInstallId;
        var key = new PreviewCacheKey(installId, snapshot);

        lock (_gate)
        {
            if (_cachedPreviewJson is not null && _cachedPreviewKey == key)
            {
                return _cachedPreviewJson;
            }
        }

        var sample = CreatePayloadObject(
            eventType: "install",
            installId: installId,
            previousVersion: null,
            snapshot: snapshot);
        var json = JsonSerializer.Serialize(sample, IndentedJson);

        lock (_gate)
        {
            _cachedPreviewKey = key;
            _cachedPreviewJson = json;
        }

        return json;
    }

    public async Task RecordStartupOrTransitionAsync()
    {
        if (_disposed || !_config.General.FirstRunCompleted || !_config.Telemetry.Enabled)
        {
            return;
        }

        string installId;
        var currentVersion = AppVersion;
        var lastVersion = _config.Telemetry.LastReportedVersion;

        lock (_gate)
        {
            if (_sessionReported && string.Equals(lastVersion, currentVersion, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _sessionReported = true;
        }

        if (!Guid.TryParse(_config.Telemetry.InstallId, out var parsedGuid))
        {
            parsedGuid = Guid.NewGuid();
            _config.UpdateTelemetry(t => t.InstallId = parsedGuid.ToString("D"));
        }

        installId = parsedGuid.ToString("D");

        string eventType;
        string? previousVersion = null;
        if (string.IsNullOrWhiteSpace(lastVersion))
        {
            eventType = "install";
        }
        else if (!string.Equals(lastVersion, currentVersion, StringComparison.OrdinalIgnoreCase))
        {
            eventType = "update";
            previousVersion = lastVersion;
        }
        else
        {
            eventType = "heartbeat";
        }

        var sent = await SendPayloadAsync(eventType, installId, previousVersion, _disposeCts.Token).ConfigureAwait(false);
        if (sent && !string.Equals(lastVersion, currentVersion, StringComparison.OrdinalIgnoreCase))
        {
            _config.UpdateTelemetry(t => t.LastReportedVersion = currentVersion);
        }
    }

    public void QueueSettingsHeartbeat()
    {
        if (_disposed || !_config.General.FirstRunCompleted || !_config.Telemetry.Enabled)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _heartbeatTimer.Change(TimeSpan.FromSeconds(3), Timeout.InfiniteTimeSpan);
        }
    }

    private void OnHeartbeatTimerElapsed(object? state)
    {
        if (_disposed || !_config.General.FirstRunCompleted || !_config.Telemetry.Enabled)
        {
            return;
        }

        var id = _config.Telemetry.InstallId;
        if (!Guid.TryParse(id, out _))
        {
            return;
        }

        _ = SendHeartbeatSafeAsync(id!);
    }

    private async Task SendHeartbeatSafeAsync(string installId)
    {
        try
        {
            await SendPayloadAsync("heartbeat", installId, previousVersion: null, _disposeCts.Token).ConfigureAwait(false);
        }
        catch
        {
            // Never surface telemetry errors to the user.
        }
    }

    private async Task ForgetInstallSafeAsync(string installId)
    {
        try
        {
            await ForgetInstallAsync(installId, _disposeCts.Token).ConfigureAwait(false);
        }
        catch
        {
            // Opt-out must still succeed locally if the Worker is unreachable.
        }
    }

    private async Task ForgetInstallAsync(string installId, CancellationToken cancellationToken)
    {
        var eventEndpoint = EffectiveEndpointUrl;
        var forgetEndpoint = TelemetryEndpointPolicy.ForgetUrlFromEventUrl(eventEndpoint);
        if (string.IsNullOrWhiteSpace(forgetEndpoint)
            || !TelemetryEndpointPolicy.IsAllowedForget(forgetEndpoint, CompiledDefaultEndpointUrl))
        {
            return;
        }

        var json = JsonSerializer.Serialize(new { installId }, CompactJson);
        using var request = new HttpRequestMessage(HttpMethod.Post, forgetEndpoint)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("User-Agent", $"Latch/{AppVersion}");
        request.Headers.TryAddWithoutValidation("X-Latch-Client", "1");
        var forgetDefault = TelemetryEndpointPolicy.ForgetUrlFromEventUrl(CompiledDefaultEndpointUrl) ?? "";
        if (!string.IsNullOrWhiteSpace(CompiledIngestToken)
            && TelemetryEndpointPolicy.ShouldSendIngestToken(forgetEndpoint, forgetDefault))
        {
            request.Headers.TryAddWithoutValidation("X-Latch-Ingest-Token", CompiledIngestToken);
        }

        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.IsSuccessStatusCode;
    }

    private async Task<bool> SendPayloadAsync(
        string eventType,
        string installId,
        string? previousVersion,
        CancellationToken cancellationToken = default)
    {
        var endpoint = EffectiveEndpointUrl;
        if (!TelemetryEndpointPolicy.IsAllowed(endpoint, CompiledDefaultEndpointUrl))
        {
            return false;
        }

        try
        {
            var payload = CreatePayloadObject(eventType, installId, previousVersion, CaptureSnapshot());
            var json = JsonSerializer.Serialize(payload, CompactJson);
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("User-Agent", $"Latch/{AppVersion}");
            request.Headers.TryAddWithoutValidation("X-Latch-Client", "1");
            if (!string.IsNullOrWhiteSpace(CompiledIngestToken)
                && TelemetryEndpointPolicy.ShouldSendIngestToken(endpoint, CompiledDefaultEndpointUrl))
            {
                request.Headers.TryAddWithoutValidation("X-Latch-Ingest-Token", CompiledIngestToken);
            }
            using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private PayloadSnapshot CaptureSnapshot()
    {
        var monitors = _monitors.GetMonitors();
        Latch.App.Native.MonitorInfoDto? primary = null;
        for (var i = 0; i < monitors.Count; i++)
        {
            if (monitors[i].IsPrimary)
            {
                primary = monitors[i];
                break;
            }
        }

        primary ??= monitors.Count > 0 ? monitors[0] : null;
        var aspectBucket = primary is null
            ? "unknown"
            : BucketAspect(primary.Bounds.Width, primary.Bounds.Height);

        var presets = _layouts.Presets;
        var customPresetCount = 0;
        for (var i = 0; i < presets.Count; i++)
        {
            var name = presets[i].Name;
            if (name is not null && !ConfigService.IsBuiltinName(name))
            {
                customPresetCount++;
            }
        }

        var g = _config.General;
        return new PayloadSnapshot(
            IsElevated: Elevation.IsCurrentProcessElevated(),
            MonitorCount: Math.Max(1, monitors.Count),
            PrimaryAspect: aspectBucket,
            DragSnapEnabled: g.DragSnapEnabled,
            DragSnapModifiers: g.DragSnapModifiers,
            SnapOnMaximize: g.SnapOnMaximize,
            CaptionSnapFlyout: g.CaptionSnapFlyout,
            AnimateWindowSnap: g.AnimateWindowSnap,
            WinArrowSnap: g.WinArrowSnap,
            ZoneGapPx: g.ZoneGapPx,
            StartWithWindows: g.StartWithWindows,
            AlwaysRunAsAdmin: g.AlwaysRunAsAdmin,
            RuleCount: _recipes.Rules.Count,
            CustomPresetCount: customPresetCount);
    }

    private static object CreatePayloadObject(
        string eventType,
        string installId,
        string? previousVersion,
        PayloadSnapshot snapshot) =>
        new
        {
            @event = eventType,
            installId,
            appVersion = AppVersion,
            previousVersion,
            osBuild = OsBuildNumber,
            arch = OsArchitecture,
            isElevated = snapshot.IsElevated,
            monitorCount = snapshot.MonitorCount,
            primaryAspect = snapshot.PrimaryAspect,
            settings = new
            {
                dragSnapEnabled = snapshot.DragSnapEnabled,
                dragSnapModifiers = snapshot.DragSnapModifiers,
                snapOnMaximize = snapshot.SnapOnMaximize,
                captionSnapFlyout = snapshot.CaptionSnapFlyout,
                animateWindowSnap = snapshot.AnimateWindowSnap,
                winArrowSnap = snapshot.WinArrowSnap,
                zoneGapPx = snapshot.ZoneGapPx,
                startWithWindows = snapshot.StartWithWindows,
                alwaysRunAsAdmin = snapshot.AlwaysRunAsAdmin,
                ruleCount = snapshot.RuleCount,
                customPresetCount = snapshot.CustomPresetCount,
            },
        };

    private static string BucketAspect(double width, double height)
    {
        if (width <= 0 || height <= 0)
        {
            return "unknown";
        }

        if (height > width)
        {
            return "portrait";
        }

        var ratio = width / height;
        return ratio switch
        {
            >= 3.2 => "32:9",
            >= 2.2 => "21:9",
            >= 1.7 => "16:9",
            >= 1.55 => "16:10",
            _ => "4:3",
        };
    }

    private static string ComputeAppVersion()
    {
        var assembly = typeof(TelemetryService).Assembly;
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }

        return assembly.GetName().Version?.ToString(3) ?? "1.0.1";
    }

    private static string? ReadMetadata(string key) =>
        typeof(TelemetryService).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.Ordinal))
            ?.Value;

    public void Dispose()
    {
        _disposed = true;
        lock (_gate)
        {
            _heartbeatTimer.Dispose();
        }

        _disposeCts.Cancel();
        _disposeCts.Dispose();
    }

    private readonly record struct PayloadSnapshot(
        bool IsElevated,
        int MonitorCount,
        string PrimaryAspect,
        bool DragSnapEnabled,
        int DragSnapModifiers,
        bool SnapOnMaximize,
        bool CaptionSnapFlyout,
        bool AnimateWindowSnap,
        bool WinArrowSnap,
        int ZoneGapPx,
        bool StartWithWindows,
        bool AlwaysRunAsAdmin,
        int RuleCount,
        int CustomPresetCount);

    private readonly record struct PreviewCacheKey(string InstallId, PayloadSnapshot Snapshot);
}
