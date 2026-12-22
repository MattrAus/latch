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
/// Turning off telemetry immediately deletes the random InstallId from disk.
/// </summary>
public sealed class TelemetryService : IDisposable
{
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

    private readonly ConfigService _config;
    private readonly MonitorService _monitors;
    private readonly LayoutSession _layouts;
    private readonly RecipeStore _recipes;
    private readonly object _gate = new();
    private CancellationTokenSource? _debounceCts;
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
    }

    public bool IsEnabled => _config.Telemetry.Enabled;

    public string DefaultEndpointUrl => ReadMetadata("LatchTelemetryUrl") ?? "";

    public string EffectiveEndpointUrl =>
        TelemetryEndpointPolicy.Resolve(_config.Telemetry.EndpointUrl, DefaultEndpointUrl);

    public void SetConsent(bool enabled)
    {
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
                t.InstallId = null;
                t.LastReportedVersion = null;
            }
        });
    }

    public string BuildPreviewJson()
    {
        var sample = CreatePayloadObject(
            eventType: "install",
            installId: _config.Telemetry.InstallId ?? "00000000-0000-4000-8000-anonymous000",
            previousVersion: null);
        return JsonSerializer.Serialize(sample, IndentedJson);
    }

    public async Task RecordStartupOrTransitionAsync()
    {
        if (_disposed || !_config.General.FirstRunCompleted || !_config.Telemetry.Enabled)
        {
            return;
        }

        string installId;
        var currentVersion = ResolveAppVersion();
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

        var sent = await SendPayloadAsync(eventType, installId, previousVersion).ConfigureAwait(false);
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

        CancellationToken token;
        lock (_gate)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = new CancellationTokenSource();
            token = _debounceCts.Token;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(3), token).ConfigureAwait(false);
                if (_disposed || !_config.General.FirstRunCompleted || !_config.Telemetry.Enabled)
                {
                    return;
                }

                var id = _config.Telemetry.InstallId;
                if (!Guid.TryParse(id, out _))
                {
                    return;
                }

                await SendPayloadAsync("heartbeat", id!, previousVersion: null, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer settings update.
            }
            catch
            {
                // Never surface telemetry errors to the user.
            }
        }, token);
    }

    private async Task<bool> SendPayloadAsync(
        string eventType,
        string installId,
        string? previousVersion,
        CancellationToken cancellationToken = default)
    {
        var endpoint = EffectiveEndpointUrl;
        if (!TelemetryEndpointPolicy.IsAllowed(endpoint, DefaultEndpointUrl))
        {
            return false;
        }

        try
        {
            var payload = CreatePayloadObject(eventType, installId, previousVersion);
            var json = JsonSerializer.Serialize(payload, CompactJson);
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("User-Agent", $"Latch/{ResolveAppVersion()}");
            request.Headers.TryAddWithoutValidation("X-Latch-Client", "1");
            var ingestToken = ReadMetadata("LatchTelemetryIngestToken");
            if (!string.IsNullOrWhiteSpace(ingestToken))
            {
                request.Headers.TryAddWithoutValidation("X-Latch-Ingest-Token", ingestToken);
            }
            using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private object CreatePayloadObject(string eventType, string installId, string? previousVersion)
    {
        var monitors = _monitors.GetMonitors();
        var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
        var aspectBucket = primary is null
            ? "unknown"
            : BucketAspect(primary.Bounds.Width, primary.Bounds.Height);

        var g = _config.General;
        var customPresetCount = _layouts.Presets.Count(p =>
            p.Name is not null && !ConfigService.IsBuiltinName(p.Name));

        return new
        {
            @event = eventType,
            installId,
            appVersion = ResolveAppVersion(),
            previousVersion,
            osBuild = Environment.OSVersion.Version.Build,
            arch = RuntimeInformation.OSArchitecture.ToString(),
            isElevated = Elevation.IsCurrentProcessElevated(),
            monitorCount = Math.Max(1, monitors.Count),
            primaryAspect = aspectBucket,
            settings = new
            {
                dragSnapEnabled = g.DragSnapEnabled,
                dragSnapModifiers = g.DragSnapModifiers,
                snapOnMaximize = g.SnapOnMaximize,
                captionSnapFlyout = g.CaptionSnapFlyout,
                animateWindowSnap = g.AnimateWindowSnap,
                winArrowSnap = g.WinArrowSnap,
                zoneGapPx = g.ZoneGapPx,
                startWithWindows = g.StartWithWindows,
                alwaysRunAsAdmin = g.AlwaysRunAsAdmin,
                ruleCount = _recipes.Rules.Count,
                customPresetCount,
            },
        };
    }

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

    private static string ResolveAppVersion()
    {
        var assembly = typeof(TelemetryService).Assembly;
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.1.0";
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
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = null;
        }
    }
}
