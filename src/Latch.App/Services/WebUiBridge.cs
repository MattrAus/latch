using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Latch.App.Native;
using Latch.Core.Aspect;
using Latch.Core.Layout;
using Latch.Core.Recipes;
using Latch.Core.Regions;
using WpfApplication = System.Windows.Application;
using WpfOpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace Latch.App.Services;

public enum WindowControlAction
{
    Minimize,
    ToggleMaximize,
    Close,
    StartDrag,
    ResizeLeft,
    ResizeRight,
    ResizeTop,
    ResizeBottom,
    ResizeTopLeft,
    ResizeTopRight,
    ResizeBottomLeft,
    ResizeBottomRight,
}

public sealed class WebUiBridge
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly AppServices _services;
    private readonly Action<string> _postJsonToWeb;
    private readonly Action<string, bool>? _syncWindowTheme;
    private readonly Func<bool>? _getIsMaximized;
    private readonly Func<bool>? _getIsWindowActive;
    private readonly Func<bool>? _getMicaEnabled;
    private readonly Action<WindowControlAction>? _controlWindow;
    private readonly Action<bool>? _setLivePreviewEnabled;
    private string _statusText = "Ready — Drag windows with your bind chord to snap into a zone.";
    private readonly Dictionary<string, string> _sentWindowIcons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _sentKnownAppIcons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _sentRuleIcons = new(StringComparer.OrdinalIgnoreCase);

    public WebUiBridge(
        AppServices services,
        Action<string> postJsonToWeb,
        Action<string, bool>? syncWindowTheme = null,
        Func<bool>? getIsMaximized = null,
        Action<WindowControlAction>? controlWindow = null,
        Func<bool>? getIsWindowActive = null,
        Func<bool>? getMicaEnabled = null,
        Action<bool>? setLivePreviewEnabled = null)
    {
        _services = services;
        _postJsonToWeb = postJsonToWeb;
        _syncWindowTheme = syncWindowTheme;
        _getIsMaximized = getIsMaximized;
        _controlWindow = controlWindow;
        _getIsWindowActive = getIsWindowActive;
        _getMicaEnabled = getMicaEnabled;
        _setLivePreviewEnabled = setLivePreviewEnabled;
    }

    public void SetStatus(string statusText, string? toastLevel = null)
    {
        _statusText = FriendlyStatus(statusText);
        if (toastLevel is "error" or "warning" ||
            _statusText.Contains("damaged", StringComparison.OrdinalIgnoreCase) ||
            _statusText.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
            _statusText.Contains("couldn't", StringComparison.OrdinalIgnoreCase))
        {
            LatchLog.Warn(_statusText);
        }

        if (toastLevel is not null)
        {
            PushToast(toastLevel, _statusText);
        }

        PushState();
    }

    public void InvalidateSentIcons()
    {
        _sentWindowIcons.Clear();
        _sentKnownAppIcons.Clear();
        _sentRuleIcons.Clear();
    }

    public void ClearMonitorPreviews()
    {
        _postJsonToWeb(JsonSerializer.Serialize(new { type = "monitorPreviewCleared" }, JsonOptions));
    }

    public void PushMonitorPreviews(IReadOnlyList<MonitorLivePreviewFrame> frames)
    {
        if (frames.Count == 0)
        {
            return;
        }

        var json = JsonSerializer.Serialize(new
        {
            type = "monitorPreview",
            frames = frames.Select(f => new
            {
                monitorKey = f.MonitorKey,
                dataUrl = f.DataUrl,
            }).ToList(),
        }, JsonOptions);
        _postJsonToWeb(json);
    }

    public void PushToast(string level, string message)
    {
        var json = JsonSerializer.Serialize(new
        {
            type = "toast",
            level,
            message,
        }, JsonOptions);
        _postJsonToWeb(json);
    }

    public void PushUpdateEvent(string eventType, string version)
    {
        var json = JsonSerializer.Serialize(new
        {
            type = eventType,
            version,
        }, JsonOptions);
        _postJsonToWeb(json);
    }

    public void AttachHotkeyEvents(HotkeyService hotkeys)
    {
        hotkeys.CaptureStateChanged += state =>
        {
            var json = JsonSerializer.Serialize(new
            {
                type = "shortcutCapture",
                actionId = state.ActionId,
                heldModifiers = state.HeldModifiers,
                hint = state.Hint,
            }, JsonOptions);
            _postJsonToWeb(json);
        };

        hotkeys.CaptureCompleted += result =>
        {
            if (result is { Success: false, Message: { } warn })
            {
                PushToast("warning", warn);
                PushState();
            }
            else if (result is { Success: true, Message: { } ok })
            {
                SetStatus(ok, "success");
            }
            else
            {
                PushState();
            }
        };
    }

    public void PushState()
    {
        var monitors = _services.Monitors.GetMonitors();
        var pinnedHwnd = _services.Borderless.PinnedHwnd;
        var lastTarget = _services.WinEvents.LastExternalForeground;
        var zoneGapPx = _services.Config.General.ZoneGapPx;
        var monitorScreenZones = new Dictionary<string, IReadOnlyList<RegionRect>>(StringComparer.OrdinalIgnoreCase);
        var monitorFullZones = new Dictionary<string, IReadOnlyList<RegionRect>>(StringComparer.OrdinalIgnoreCase);

        var monitorDtos = monitors.Select((m, idx) =>
        {
            var layout = _services.Layouts.GetActive(m.Key, m.WorkArea);
            var localWork = new RegionRect(0, 0, m.WorkArea.Width, m.WorkArea.Height);
            var leaves = RegionGeometry.Flatten(layout, localWork);
            monitorScreenZones[m.Key] = RegionGeometry.Flatten(layout, m.WorkArea);
            monitorFullZones[m.Key] = RegionGeometry.Flatten(layout, m.Bounds);

            return new
            {
                key = m.Key,
                label = m.IsPrimary ? "Primary Display" : $"Display {idx + 1}",
                deviceName = m.DeviceName,
                isPrimary = m.IsPrimary,
                x = (int)Math.Round(m.Bounds.X),
                y = (int)Math.Round(m.Bounds.Y),
                // Work-area size drives zone math; full bounds size drives the multi-mon arrangement.
                width = (int)Math.Round(m.WorkArea.Width),
                height = (int)Math.Round(m.WorkArea.Height),
                boundsWidth = (int)Math.Round(m.Bounds.Width),
                boundsHeight = (int)Math.Round(m.Bounds.Height),
                activeLayoutName = layout.Name ?? "Custom",
                defaultLayoutName = _services.Config.GetDefaultLayoutName(m.Key),
                zones = leaves.Select((leaf, zIdx) =>
                {
                    var w = (int)Math.Round(leaf.Width);
                    var h = (int)Math.Round(leaf.Height);
                    return new
                    {
                        index = zIdx,
                        x = (int)Math.Round(leaf.X),
                        y = (int)Math.Round(leaf.Y),
                        width = w,
                        height = h,
                        aspect = DescribeAspect(w, h),
                    };
                }).ToList(),
            };
        }).ToList();

        var presetDtos = _services.Layouts.Presets.Select(p =>
        {
            var name = p.Name ?? "Preset";
            var boxes = RegionGeometry.Flatten(p, new RegionRect(0, 0, 10000, 10000))
                .Select(b => new
                {
                    x = b.X / 100.0,
                    y = b.Y / 100.0,
                    width = b.Width / 100.0,
                    height = b.Height / 100.0,
                })
                .ToList();

            var monitorZones = monitors.ToDictionary(
                m => m.Key,
                m =>
                {
                    var localWork = new RegionRect(0, 0, m.WorkArea.Width, m.WorkArea.Height);
                    return RegionGeometry.Flatten(p, localWork)
                        .Select((leaf, zIdx) =>
                        {
                            var w = (int)Math.Round(leaf.Width);
                            var h = (int)Math.Round(leaf.Height);
                            return new
                            {
                                index = zIdx,
                                x = (int)Math.Round(leaf.X),
                                y = (int)Math.Round(leaf.Y),
                                width = w,
                                height = h,
                                aspect = DescribeAspect(w, h),
                            };
                        })
                        .ToList();
                },
                StringComparer.OrdinalIgnoreCase);

            return new
            {
                name,
                isCustom = !ConfigService.IsBuiltinName(name),
                zoneCount = boxes.Count,
                boxes,
                monitorZones,
            };
        }).ToList();

        var openWindows = _services.Snapper.GetOpenSnappableWindows();
        var windowDtos = openWindows.Select((w, i) =>
        {
            int? snappedZoneIndex = null;
            var hasBounds = _services.SnapAnimator.TryGetActiveTarget(w.Hwnd, out var visBounds)
                            || WindowPlacement.TryGetVisibleBounds(w.Hwnd, out visBounds);

            if (w.Monitor is { } wMon
                && hasBounds
                && monitorScreenZones.TryGetValue(wMon.Key, out var screenLeaves))
            {
                monitorFullZones.TryGetValue(wMon.Key, out var fullLeaves);
                for (var zIdx = 0; zIdx < screenLeaves.Count; zIdx++)
                {
                    var rawLeaf = screenLeaves[zIdx];
                    var gappedLeaf = RegionGeometry.ApplyGap(rawLeaf, zoneGapPx);
                    if (WindowPlacement.RectApproximatelyEquals(visBounds, gappedLeaf, tolerance: 22)
                        || WindowPlacement.RectApproximatelyEquals(visBounds, rawLeaf, tolerance: 22)
                        || (fullLeaves is not null
                            && zIdx < fullLeaves.Count
                            && WindowPlacement.RectApproximatelyEquals(visBounds, fullLeaves[zIdx], tolerance: 22)))
                    {
                        snappedZoneIndex = zIdx;
                        break;
                    }
                }
            }

            var visual = _services.AppIcons.ResolveForWindow(w.ExeName, w.ExePath);
            var isPinned = _services.Borderless.IsWindowPinned(w.Hwnd);
            var hasPreLatch = _services.Snapper.HasPreLatchState(w.Hwnd);
            var hwndText = FormatHwnd(w.Hwnd);

            return new
            {
                hwnd = hwndText,
                title = w.Title,
                exeName = w.ExeName,
                exePath = visual.ExePath,
                appName = visual.AppName,
                iconDataUrl = TakeIconIfChanged(_sentWindowIcons, hwndText + "|" + w.ExeName, visual.IconDataUrl),
                monitorKey = w.Monitor?.Key,
                isPinned,
                isRecentTarget = lastTarget != IntPtr.Zero ? w.Hwnd == lastTarget : i == 0,
                snappedZoneIndex,
                hasPreLatch,
                isLatched = hasPreLatch || isPinned || snappedZoneIndex.HasValue,
            };
        }).ToList();

        var knownAppDtos = _services.AppIcons.GetKnownApps(openWindows).Select(a => new
        {
            exeName = a.ExeName,
            appName = a.AppName,
            exePath = a.ExePath,
            iconDataUrl = TakeIconIfChanged(_sentKnownAppIcons, a.ExeName, a.IconDataUrl),
            isRunning = a.IsRunning,
            source = a.Source,
        }).ToList();

        var ruleDtos = _services.Recipes.Rules.Select(r =>
        {
            var visual = _services.AppIcons.ResolveForRule(r.ExeName, r.ExePath);
            return new
            {
                enabled = r.Enabled,
                exeName = r.ExeName,
                exePath = visual.ExePath ?? r.ExePath,
                appName = visual.AppName,
                iconDataUrl = TakeIconIfChanged(_sentRuleIcons, r.ExeName, visual.IconDataUrl),
                presetName = r.PresetName,
                monitorKey = r.MonitorKey,
                targetZoneIndex = r.TargetZoneIndex,
                forceSeconds = r.ForceSeconds,
                snapMode = r.SnapMode switch
                {
                    AppSnapMode.ForceBorderless => "forceBorderless",
                    AppSnapMode.None => "none",
                    _ => "soft",
                },
                flash = r.Flash,
                restoreOnClose = r.RestoreOnClose,
                trigger = r.Trigger switch
                {
                    AppRuleTrigger.Focus => "focus",
                    AppRuleTrigger.Restore => "restore",
                    _ => "shown",
                },
                delayMs = r.DelayMs,
                stealFocus = r.StealFocus,
                excludeExeNames = r.ExcludeExeNames,
            };
        }).ToList();

        var workspaceDtos = _services.Workspaces.Profiles.Select(p => new
        {
            name = p.Name,
            placements = p.Placements.Select(pl => new
            {
                exeName = pl.ExeName,
                monitorKey = pl.MonitorKey,
                zoneIndex = pl.ZoneIndex,
                presetName = pl.PresetName,
            }).ToList(),
        }).ToList();

        var general = _services.Config.General;
        var payload = new
        {
            type = "state",
            data = new
            {
                monitors = monitorDtos,
                presets = presetDtos,
                windows = windowDtos,
                knownApps = knownAppDtos,
                rules = ruleDtos,
                workspaceProfiles = workspaceDtos,
                ruleExcludeExeNames = _services.Config.LoadOrCreateDefault().RuleExcludeExeNames,
                general = new
                {
                    firstRunCompleted = general.FirstRunCompleted,
                    startWithWindows = general.StartWithWindows,
                    alwaysRunAsAdmin = general.AlwaysRunAsAdmin,
                    dragSnapEnabled = general.DragSnapEnabled,
                    dragSnapModifiers = general.DragSnapModifiers,
                    snapOnMaximize = general.SnapOnMaximize,
                    captionSnapFlyout = general.CaptionSnapFlyout,
                    animateWindowSnap = general.AnimateWindowSnap,
                    winArrowSnap = general.WinArrowSnap,
                    preferEmptyZones = general.PreferEmptyZones,
                    packOnVacate = general.PackOnVacate,
                    softSpatialMemory = general.SoftSpatialMemory,
                    zoneGapPx = general.ZoneGapPx,
                },
                telemetry = new
                {
                    enabled = _services.Telemetry.IsEnabled,
                    previewJson = _services.Telemetry.BuildPreviewJson(),
                },
                systemTheme = new
                {
                    isDark = _services.Theme.IsDarkTheme,
                    accentHex = _services.Theme.AccentHex,
                },
                isMaximized = _getIsMaximized?.Invoke() ?? false,
                isWindowActive = _getIsWindowActive?.Invoke() ?? true,
                micaEnabled = _getMicaEnabled?.Invoke() ?? false,
                pinnedHwnd = pinnedHwnd.HasValue ? FormatHwnd(pinnedHwnd.Value) : null,
                isElevated = Elevation.IsCurrentProcessElevated(),
                hotkeyRegistrationIssueCount = _services.Hotkeys?.UnavailableCount ?? 0,
                shortcutBindings = (_services.Hotkeys?.GetBindingSnapshots() ?? [])
                    .Select(b => new
                    {
                        id = b.Id,
                        label = b.Label,
                        group = b.Group,
                        keys = b.Keys,
                        display = b.Display,
                        unavailable = b.Unavailable,
                        isCustom = b.IsCustom,
                        isDisabled = b.IsDisabled,
                    })
                    .ToList(),
                statusText = _statusText,
                appVersion = ResolveAppVersion(),
                configPath = _services.Config.ConfigPath,
                updates = new
                {
                    checkOnStartup = _services.Updates.CheckOnStartup,
                    checkInProgress = _services.Updates.CheckInProgress,
                    downloadInProgress = _services.Updates.DownloadInProgress,
                    downloadProgress = _services.Updates.DownloadProgress,
                    pendingVersion = _services.Updates.PendingVersion,
                    readyToRestartVersion = _services.Updates.ReadyToRestartVersion,
                    pendingSizeBytes = _services.Updates.PendingSizeBytes,
                    releaseNotes = _services.Updates.ReleaseNotes,
                    lastCheckMessage = _services.Updates.LastCheckMessage ?? "",
                },
                publisher = new
                {
                    name = "MattrAus",
                    copyright = "Copyright © 2026 MattrAus",
                },
            },
        };

        _postJsonToWeb(JsonSerializer.Serialize(payload, JsonOptions));
    }

    public void HandleMessage(string rawJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeProp))
            {
                return;
            }

            var cmdType = typeProp.GetString();
            switch (cmdType)
            {
                case "getState":
                    InvalidateSentIcons();
                    PushState();
                    break;

                case "refreshWindows":
                    PushState();
                    break;

                case "setLiveMonitorPreview":
                {
                    var enabled = root.TryGetProperty("enabled", out var liveProp)
                        && liveProp.ValueKind == JsonValueKind.True;
                    _setLivePreviewEnabled?.Invoke(enabled);
                    break;
                }

                case "reportPreviewStageBounds":
                {
                    var left = root.TryGetProperty("left", out var l) ? l.GetDouble() : 0;
                    var top = root.TryGetProperty("top", out var t) ? t.GetDouble() : 0;
                    var width = root.TryGetProperty("width", out var w) ? w.GetDouble() : 0;
                    var height = root.TryGetProperty("height", out var h) ? h.GetDouble() : 0;
                    _services.LivePreview.SetStageClientBounds(left, top, width, height);
                    break;
                }

                case "reportPreviewBezels":
                {
                    if (!root.TryGetProperty("bezels", out var bezelsEl)
                        || bezelsEl.ValueKind != JsonValueKind.Array)
                    {
                        break;
                    }

                    var bezels = new List<PreviewBezelBounds>();
                    foreach (var item in bezelsEl.EnumerateArray())
                    {
                        var key = item.TryGetProperty("monitorKey", out var keyEl)
                            ? keyEl.GetString()
                            : null;
                        if (string.IsNullOrWhiteSpace(key))
                        {
                            continue;
                        }

                        bezels.Add(new PreviewBezelBounds(
                            key,
                            item.TryGetProperty("left", out var bl) ? bl.GetDouble() : 0,
                            item.TryGetProperty("top", out var bt) ? bt.GetDouble() : 0,
                            item.TryGetProperty("width", out var bw) ? bw.GetDouble() : 0,
                            item.TryGetProperty("height", out var bh) ? bh.GetDouble() : 0));
                    }

                    _services.LivePreview.SetBezelClientBounds(bezels);
                    break;
                }

                case "syncWindowTheme":
                {
                    var mode = GetString(root, "mode") ?? "system";
                    var isDark = root.TryGetProperty("isDark", out var idProp)
                        ? idProp.GetBoolean()
                        : _services.Theme.IsDarkTheme;
                    _syncWindowTheme?.Invoke(mode, isDark);
                    break;
                }

                case "windowMinimize":
                    _controlWindow?.Invoke(WindowControlAction.Minimize);
                    break;

                case "windowToggleMaximize":
                    _controlWindow?.Invoke(WindowControlAction.ToggleMaximize);
                    break;

                case "windowClose":
                    _controlWindow?.Invoke(WindowControlAction.Close);
                    break;

                case "windowStartDrag":
                    _controlWindow?.Invoke(WindowControlAction.StartDrag);
                    break;

                case "windowStartResize":
                {
                    var edge = GetString(root, "edge");
                    var resizeAction = edge switch
                    {
                        "left" => (WindowControlAction?)WindowControlAction.ResizeLeft,
                        "right" => WindowControlAction.ResizeRight,
                        "top" => WindowControlAction.ResizeTop,
                        "bottom" => WindowControlAction.ResizeBottom,
                        "topLeft" => WindowControlAction.ResizeTopLeft,
                        "topRight" => WindowControlAction.ResizeTopRight,
                        "bottomLeft" => WindowControlAction.ResizeBottomLeft,
                        "bottomRight" => WindowControlAction.ResizeBottomRight,
                        _ => null,
                    };

                    if (resizeAction.HasValue)
                    {
                        _controlWindow?.Invoke(resizeAction.Value);
                    }

                    break;
                }

                case "snapWindowToZone":
                {
                    var hwnd = ParseHwnd(GetString(root, "hwnd"));
                    var monitorKey = GetString(root, "monitorKey");
                    var zoneIndex = root.TryGetProperty("zoneIndex", out var zi) ? zi.GetInt32() : 0;
                    var forceBorderless = root.TryGetProperty("forceBorderless", out var fb) && fb.GetBoolean();
                    var monitor = _services.Monitors.FromKey(monitorKey ?? "") ?? _services.Monitors.FromCursor();

                    if (hwnd == IntPtr.Zero || !WindowSnapper.IsSnappable(hwnd))
                    {
                        SetStatus("Window is no longer available — refreshed window list.", "warning");
                        break;
                    }

                    if (forceBorderless)
                    {
                        _services.Borderless.TryForceWindow(hwnd, null, zoneIndex, monitor);
                        PushState();
                        break;
                    }

                    var title = WindowSnapper.TryGetTitle(hwnd);
                    if (_services.Snapper.TrySnapOrForceToZoneIndex(hwnd, zoneIndex, _services.Borderless, monitor))
                    {
                        SetStatus($"Latched “{title}” into Zone {zoneIndex + 1}.", "success");
                    }
                    else
                    {
                        SetStatus("Could not move that window (run Latch as Administrator for elevated apps).", "error");
                    }

                    break;
                }

                case "forceWindow":
                {
                    var hwnd = ParseHwnd(GetString(root, "hwnd"));
                    var monitorKey = GetString(root, "monitorKey");
                    var pinned = root.TryGetProperty("pinned", out var p) && p.GetBoolean();
                    var monitor = _services.Monitors.FromKey(monitorKey ?? "");

                    var duration = pinned ? Timeout.InfiniteTimeSpan : (TimeSpan?)null;
                    if (_services.Borderless.TryForceWindow(hwnd, duration, zoneIndex: null, monitorOverride: monitor))
                    {
                        PushToast("success", pinned
                            ? "Pinned borderless window continuously (Alt+Win+U to unlatch)."
                            : "Forcing borderless into zone for 15s…");
                    }
                    else
                    {
                        PushToast("error", "Could not force that window (check elevation or Borderless mode).");
                    }

                    PushState();
                    break;
                }

                case "unlatchWindow":
                {
                    var hwnd = ParseHwnd(GetString(root, "hwnd"));
                    if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
                    {
                        SetStatus("Window is no longer available — refreshed window list.", "warning");
                        break;
                    }

                    var title = WindowSnapper.TryGetTitle(hwnd);
                    if (_services.Snapper.TryUnlatchWindow(hwnd, _services.Borderless, allowFallbackRestore: true))
                    {
                        SetStatus(
                            string.IsNullOrWhiteSpace(title)
                                ? "Unlatched window."
                                : $"Unlatched “{title}”.",
                            "success");
                    }
                    else
                    {
                        SetStatus(
                            "Could not restore that window (run Latch as Administrator for elevated apps).",
                            "error");
                    }

                    break;
                }

                case "stopForcing":
                {
                    var pinnedTarget = _services.Borderless.PinnedHwnd;
                    var pinnedTitle = pinnedTarget.HasValue ? WindowSnapper.TryGetTitle(pinnedTarget.Value) : "";
                    _services.Borderless.UnpinAndRestoreAll();
                    var stopMsg = string.IsNullOrWhiteSpace(pinnedTitle)
                        ? "Stopped forcing and unlatched window."
                        : $"Unlatched “{pinnedTitle}”.";
                    SetStatus(stopMsg, "info");
                    break;
                }

                case "applyPreset":
                {
                    var monitorKey = GetString(root, "monitorKey");
                    var presetName = GetString(root, "presetName");
                    _services.Highlight.ClearPresetPreview(animate: false);
                    if (!string.IsNullOrWhiteSpace(presetName))
                    {
                        var mon = _services.Monitors.FromKey(monitorKey ?? "");
                        var applied = _services.Controller.ApplyPresetAndFlash(presetName, mon);
                        SetStatus($"Applied preset “{applied.Name}”.", "success");
                    }

                    break;
                }

                case "setDefaultLayout":
                {
                    var monitorKey = GetString(root, "monitorKey") ?? "";
                    var presetName = root.TryGetProperty("presetName", out var pn) && pn.ValueKind is JsonValueKind.Null
                        ? null
                        : GetString(root, "presetName")?.Trim();

                    if (string.IsNullOrWhiteSpace(presetName))
                    {
                        _services.Config.SetDefaultLayout(monitorKey, null);
                        SetStatus("Cleared default layout for this display.", "info");
                    }
                    else if (_services.Layouts.FindPreset(presetName) is null)
                    {
                        PushToast("error", $"Unknown layout “{presetName}”.");
                        PushState();
                        break;
                    }
                    else
                    {
                        _services.Config.SetDefaultLayout(monitorKey, presetName);
                        SetStatus($"“{presetName}” is the default layout for this display.", "success");
                    }

                    PushState();
                    break;
                }

                case "previewPreset":
                {
                    var monitorKey = GetString(root, "monitorKey");
                    var presetName = GetString(root, "presetName");
                    if (!string.IsNullOrWhiteSpace(presetName))
                    {
                        var mon = _services.Controller.ResolveMonitor(_services.Monitors.FromKey(monitorKey ?? ""));
                        var preset = _services.Layouts.FindPreset(presetName);
                        if (preset is not null)
                        {
                            _services.Highlight.PreviewPreset(mon, preset);
                        }
                    }

                    break;
                }

                case "clearPresetPreview":
                    _services.Highlight.ClearPresetPreview();
                    break;

                case "createPreset":
                {
                    var monitorKey = GetString(root, "monitorKey");
                    var name = GetString(root, "name")?.Trim() ?? "Custom Layout";
                    var template = GetString(root, "templatePresetName");
                    var openEditor = root.TryGetProperty("openEditor", out var oe) && oe.GetBoolean();
                    _services.Highlight.ClearPresetPreview(animate: false);

                    if (openEditor)
                    {
                        WpfApplication.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            var mon = _services.Monitors.FromKey(monitorKey ?? "");
                            var created = _services.Controller.CreateCustomPreset(name, template, mon, openEditor: true);
                            if (created is not null)
                            {
                                SetStatus($"Saved layout “{created.Name}”.", "success");
                            }
                            else
                            {
                                PushState();
                            }
                        });
                    }
                    else
                    {
                        var mon = _services.Monitors.FromKey(monitorKey ?? "");
                        var created = _services.Controller.CreateCustomPreset(name, template, mon, openEditor: false);
                        if (created is not null)
                        {
                            SetStatus($"Saved layout “{created.Name}”.", "success");
                        }
                        else
                        {
                            PushState();
                        }
                    }

                    break;
                }

                case "duplicatePreset":
                {
                    var monitorKey = GetString(root, "monitorKey");
                    var sourceName = GetString(root, "presetName")?.Trim() ?? "Layout";
                    var openEditor = root.TryGetProperty("openEditor", out var oe) && oe.GetBoolean();
                    _services.Highlight.ClearPresetPreview(animate: false);

                    if (openEditor)
                    {
                        WpfApplication.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            var mon = _services.Monitors.FromKey(monitorKey ?? "");
                            var copy = _services.Controller.CreateCustomPreset($"{sourceName} Copy", sourceName, mon, openEditor: true);
                            if (copy is not null)
                            {
                                SetStatus($"Saved layout “{copy.Name}”.", "success");
                            }
                            else
                            {
                                PushState();
                            }
                        });
                    }
                    else
                    {
                        var mon = _services.Monitors.FromKey(monitorKey ?? "");
                        var copy = _services.Controller.CreateCustomPreset($"{sourceName} Copy", sourceName, mon, openEditor: false);
                        if (copy is not null)
                        {
                            SetStatus($"Duplicated as “{copy.Name}”.", "success");
                        }
                        else
                        {
                            PushState();
                        }
                    }

                    break;
                }

                case "renamePreset":
                {
                    var oldName = GetString(root, "oldName")?.Trim() ?? "";
                    var newName = GetString(root, "newName")?.Trim() ?? "";
                    if (_services.Controller.RenameCustomPreset(oldName, newName))
                    {
                        SetStatus($"Renamed preset to “{newName}”.", "success");
                    }
                    else
                    {
                        PushToast("error", "Preset name already exists or is built-in.");
                        PushState();
                    }

                    break;
                }

                case "editPreset":
                {
                    var monitorKey = GetString(root, "monitorKey");
                    var presetName = GetString(root, "presetName");
                    _services.Highlight.ClearPresetPreview(animate: false);

                    WpfApplication.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        var mon = _services.Monitors.FromKey(monitorKey ?? "");
                        var preset = _services.Layouts.FindPreset(presetName);
                        var saved = _services.Controller.OpenRegionEditor(mon, preset);
                        if (saved is not null)
                        {
                            SetStatus($"Saved layout “{saved.Name}”.", "success");
                        }
                        else
                        {
                            PushState();
                        }
                    });

                    break;
                }

                case "deletePreset":
                {
                    var presetName = GetString(root, "presetName");
                    if (!string.IsNullOrWhiteSpace(presetName) && _services.Layouts.RemoveCustomPreset(presetName))
                    {
                        _services.Config.RemoveDefaultLayoutReferences(presetName);
                        _services.Controller.Persist();
                        SetStatus($"Deleted preset “{presetName}”.", "info");
                    }

                    break;
                }

                case "cyclePreset":
                {
                    var monitorKey = GetString(root, "monitorKey");
                    var mon = _services.Monitors.FromKey(monitorKey ?? "");
                    var next = _services.Controller.CycleAndFlash(mon);
                    SetStatus($"Switched to “{next.Name}”.");
                    break;
                }

                case "autoColumns":
                {
                    var monitorKey = GetString(root, "monitorKey");
                    var mon = _services.Monitors.FromKey(monitorKey ?? "");
                    var layout = _services.Controller.ApplyAspectAwareColumns(mon);
                    SetStatus($"Applied aspect-aware columns ({layout.Name}).", "success");
                    break;
                }

                case "flashMonitor":
                {
                    var monitorKey = GetString(root, "monitorKey");
                    var mon = _services.Monitors.FromKey(monitorKey ?? "");
                    _services.Controller.HighlightActive(mon);
                    SetStatus("Flashed numbered zones on screen.");
                    break;
                }

                case "openZoneEditor":
                {
                    var monitorKey = GetString(root, "monitorKey");
                    _services.Highlight.ClearPresetPreview(animate: false);

                    WpfApplication.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        var mon = _services.Monitors.FromKey(monitorKey ?? "");
                        var saved = _services.Controller.OpenRegionEditor(mon);
                        if (saved is not null)
                        {
                            SetStatus($"Saved layout “{saved.Name}”.", "success");
                        }
                        else
                        {
                            PushState();
                        }
                    });

                    break;
                }

                case "beginShortcutCapture":
                {
                    var actionId = GetString(root, "actionId");
                    if (string.IsNullOrWhiteSpace(actionId))
                    {
                        break;
                    }

                    if (_services.Hotkeys?.BeginCapture(actionId) != true)
                    {
                        PushToast("error", "Could not start shortcut capture.");
                    }

                    break;
                }

                case "cancelShortcutCapture":
                    _services.Hotkeys?.CancelCapture();
                    break;

                case "resetShortcut":
                {
                    var actionId = GetString(root, "actionId");
                    if (string.IsNullOrWhiteSpace(actionId))
                    {
                        break;
                    }

                    var result = _services.Hotkeys?.ResetToDefault(actionId);
                    if (result is { Success: false, Message: { } warn })
                    {
                        PushToast("warning", warn);
                        PushState();
                    }
                    else if (result is { Success: true, Message: { } ok })
                    {
                        SetStatus(ok, "success");
                    }
                    else
                    {
                        PushState();
                    }

                    break;
                }

                case "setShortcut":
                {
                    var actionId = GetString(root, "actionId");
                    if (string.IsNullOrWhiteSpace(actionId))
                    {
                        break;
                    }

                    var modifiers = root.TryGetProperty("modifiers", out var modProp) ? modProp.GetInt32() : 0;
                    var virtualKey = root.TryGetProperty("virtualKey", out var vkProp) ? vkProp.GetInt32() : 0;
                    var result = _services.Hotkeys?.TrySetBinding(actionId, modifiers, virtualKey);
                    if (result is { Success: true })
                    {
                        _services.Config.AdoptPrivilegedConfig();
                    }

                    if (result is { Success: false, Message: { } msg })
                    {
                        PushToast("warning", msg);
                        PushState();
                    }
                    else if (result is { Success: true, Message: { } ok })
                    {
                        SetStatus(ok, "success");
                    }
                    else
                    {
                        PushState();
                    }

                    break;
                }

                case "clearShortcut":
                {
                    var actionId = GetString(root, "actionId");
                    if (string.IsNullOrWhiteSpace(actionId))
                    {
                        break;
                    }

                    var result = _services.Hotkeys?.TrySetBinding(actionId, 0, 0);
                    if (result is { Success: true })
                    {
                        _services.Config.AdoptPrivilegedConfig();
                    }

                    if (result is { Success: false, Message: { } warn })
                    {
                        PushToast("warning", warn);
                        PushState();
                    }
                    else if (result is { Success: true, Message: { } ok })
                    {
                        SetStatus(ok, "success");
                    }
                    else
                    {
                        PushState();
                    }

                    break;
                }

                case "completeOnboarding":
                {
                    var alwaysAdmin = root.TryGetProperty("alwaysRunAsAdmin", out var aaProp) && aaProp.GetBoolean();
                    var startWithWin = root.TryGetProperty("startWithWindows", out var swwProp) && swwProp.GetBoolean();
                    var telemetryOn = root.TryGetProperty("telemetryEnabled", out var telProp) && telProp.GetBoolean();

                    _services.Config.UpdateGeneral(g =>
                    {
                        g.FirstRunCompleted = true;
                        g.AlwaysRunAsAdmin = alwaysAdmin;
                        g.StartWithWindows = startWithWin;
                    });

                    _services.Telemetry.SetConsent(telemetryOn);
                    _services.StartupElevation.ApplyStartupRegistration(startWithWin, alwaysAdmin, out _);
                    _ = _services.Telemetry.RecordStartupOrTransitionAsync();

                    if (alwaysAdmin && !_services.StartupElevation.IsElevated)
                    {
                        (WpfApplication.Current as App)?.ReleaseSingleInstanceLock();
                        if (_services.StartupElevation.TryStartElevatedInstance(
                                [StartupElevationService.FlashLayoutsAfterSetupArg]))
                        {
                            WpfApplication.Current?.Dispatcher.BeginInvoke(() =>
                            {
                                (WpfApplication.Current.MainWindow as MainWindow)?.PrepareForExit();
                                WpfApplication.Current.Shutdown();
                            });
                            break;
                        }

                        _services.Config.UpdateGeneral(g => g.AlwaysRunAsAdmin = false);
                        _services.StartupElevation.ApplyStartupRegistration(startWithWin, alwaysRunAsAdmin: false, out _);
                        PushToast(
                            "warning",
                            "Administrator prompt cancelled. Latch stayed in standard mode. You can enable Admin anytime in Preferences.");
                        _services.Controller.FlashActiveLayouts();
                        PushState();
                        break;
                    }

                    _services.Controller.FlashActiveLayouts();
                    SetStatus("Setup saved. Hold Shift while dragging, or press Win+Arrow, to snap.", "success");
                    break;
                }

                case "relaunchAsAdmin":
                {
                    if (_services.StartupElevation.IsElevated)
                    {
                        PushToast("info", "Latch is already running as Administrator.");
                        break;
                    }

                    (WpfApplication.Current as App)?.ReleaseSingleInstanceLock();
                    if (_services.StartupElevation.TryStartElevatedInstance())
                    {
                        WpfApplication.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            (WpfApplication.Current.MainWindow as MainWindow)?.PrepareForExit();
                            WpfApplication.Current.Shutdown();
                        });
                    }
                    else
                    {
                        PushToast("warning", "Administrator elevation was cancelled.");
                    }

                    break;
                }

                case "updateGeneral":
                {
                    var prevAdmin = _services.Config.General.AlwaysRunAsAdmin;
                    var prevStart = _services.Config.General.StartWithWindows;
                    var prevTelemetry = _services.Telemetry.IsEnabled;

                    bool? dragSnapEnabled = root.TryGetProperty("dragSnapEnabled", out var dse)
                        && dse.ValueKind is JsonValueKind.True or JsonValueKind.False
                        ? dse.GetBoolean()
                        : null;
                    int? dragSnapModifiers = root.TryGetProperty("dragSnapModifiers", out var dsm)
                        && dsm.ValueKind == JsonValueKind.Number
                        ? dsm.GetInt32()
                        : null;
                    var legacyMode = GetString(root, "dragSnapMode");
                    bool? legacyShiftDrag = null;
                    if (root.TryGetProperty("shiftDragSnap", out var sd)
                        && sd.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        legacyShiftDrag = sd.GetBoolean();
                    }

                    var snapMax = !root.TryGetProperty("snapOnMaximize", out var sm) || sm.GetBoolean();
                    var captionFlyout = !root.TryGetProperty("captionSnapFlyout", out var cs) || cs.GetBoolean();
                    var animateSnap = root.TryGetProperty("animateWindowSnap", out var aws)
                        ? aws.GetBoolean()
                        : _services.Config.General.AnimateWindowSnap;
                    var winArrow = root.TryGetProperty("winArrowSnap", out var was)
                        ? was.GetBoolean()
                        : _services.Config.General.WinArrowSnap;
                    var preferEmpty = root.TryGetProperty("preferEmptyZones", out var pez)
                        ? pez.GetBoolean()
                        : _services.Config.General.PreferEmptyZones;
                    var packVacate = root.TryGetProperty("packOnVacate", out var pov)
                        ? pov.GetBoolean()
                        : _services.Config.General.PackOnVacate;
                    var softSpatial = root.TryGetProperty("softSpatialMemory", out var ssm)
                        ? ssm.GetBoolean()
                        : _services.Config.General.SoftSpatialMemory;
                    var startWithWin = root.TryGetProperty("startWithWindows", out var sww)
                        ? sww.GetBoolean()
                        : prevStart;
                    var alwaysAdmin = root.TryGetProperty("alwaysRunAsAdmin", out var ara)
                        ? ara.GetBoolean()
                        : prevAdmin;
                    var gap = root.TryGetProperty("zoneGapPx", out var gp) ? Math.Clamp(gp.GetInt32(), 0, 48) : 0;

                    _services.Config.UpdateGeneral(g =>
                    {
                        var binding = dragSnapEnabled is not null || dragSnapModifiers is not null
                            ? Latch.Core.Config.DragSnapModes.Resolve(
                                dragSnapEnabled ?? g.DragSnapEnabled,
                                dragSnapModifiers ?? g.DragSnapModifiers,
                                legacyMode: null,
                                legacyBool: null)
                            : Latch.Core.Config.DragSnapModes.Resolve(
                                enabled: null,
                                modifiers: null,
                                legacyMode,
                                legacyShiftDrag);

                        g.DragSnapEnabled = binding.Enabled;
                        g.DragSnapModifiers = binding.BaseModifiers;
                        g.DragSnapMode = null;
                        g.ShiftDragSnap = null;
                        g.SnapOnMaximize = snapMax;
                        g.CaptionSnapFlyout = captionFlyout;
                        g.AnimateWindowSnap = animateSnap;
                        g.WinArrowSnap = winArrow;
                        g.PreferEmptyZones = preferEmpty;
                        g.PackOnVacate = packVacate;
                        g.SoftSpatialMemory = softSpatial;
                        g.StartWithWindows = startWithWin;
                        g.AlwaysRunAsAdmin = alwaysAdmin;
                        g.ZoneGapPx = gap;
                    });

                    if (root.TryGetProperty("telemetryEnabled", out var telProp))
                    {
                        var nextTelemetry = telProp.GetBoolean();
                        if (nextTelemetry != prevTelemetry)
                        {
                            _services.Telemetry.SetConsent(nextTelemetry);
                            if (nextTelemetry)
                            {
                                _ = _services.Telemetry.RecordStartupOrTransitionAsync();
                            }
                        }
                    }

                    if (startWithWin != prevStart || alwaysAdmin != prevAdmin)
                    {
                        _services.StartupElevation.ApplyStartupRegistration(startWithWin, alwaysAdmin, out _);
                    }

                    if (alwaysAdmin && !prevAdmin && !_services.StartupElevation.IsElevated)
                    {
                        (WpfApplication.Current as App)?.ReleaseSingleInstanceLock();
                        if (_services.StartupElevation.TryStartElevatedInstance())
                        {
                            WpfApplication.Current?.Dispatcher.BeginInvoke(() =>
                            {
                                (WpfApplication.Current.MainWindow as MainWindow)?.PrepareForExit();
                                WpfApplication.Current.Shutdown();
                            });
                            break;
                        }

                        _services.Config.UpdateGeneral(g => g.AlwaysRunAsAdmin = false);
                        _services.StartupElevation.ApplyStartupRegistration(startWithWin, alwaysRunAsAdmin: false, out _);
                        PushToast("warning", "Administrator prompt cancelled. Latch stayed in standard mode.");
                        PushState();
                        break;
                    }

                    _services.Telemetry.QueueSettingsHeartbeat();
                    var dragLabel = Latch.Core.Config.DragSnapModes.OverlayPrefix(
                        new Latch.Core.Config.DragSnapBinding(
                            _services.Config.General.DragSnapEnabled,
                            _services.Config.General.DragSnapModifiers));
                    if (!_services.Config.General.DragSnapEnabled)
                    {
                        dragLabel = "Disabled";
                    }

                    SetStatus(
                        $"Updated preferences (Drag snap: {dragLabel}, Win+Arrow {(winArrow ? "ON" : "OFF")}, Gap {gap}px).");
                    break;
                }

                case "clearSpatialMemory":
                {
                    _services.SpatialMemory.ClearAll();
                    PushToast("success", "Cleared spatial memory hints.");
                    SetStatus("Cleared soft spatial memory.");
                    break;
                }

                case "openDonate":
                {
                    OpenWithExplorerShell(LatchSupportLinks.SponsorUrl);
                    break;
                }

                case "openSupportLink":
                {
                    var target = GetString(root, "target");
                    var customUrl = GetString(root, "url");
                    var activeUpdateVer = _services.Updates.ReadyToRestartVersion
                                          ?? _services.Updates.PendingVersion;
                    var url = target switch
                    {
                        "sponsor" => LatchSupportLinks.SponsorUrl,
                        "bugReport" => LatchSupportLinks.BuildBugReportUrl(
                            _services.Monitors,
                            ResolveAppVersion()),
                        "featureRequest" => LatchSupportLinks.FeatureRequestUrl,
                        "supportGuide" => LatchSupportLinks.SupportGuideUrl,
                        "license" => LatchSupportLinks.LicenseUrl,
                        "privacy" => LatchSupportLinks.PrivacyUrl,
                        "releasePage" => LatchSupportLinks.BuildReleaseTagUrl(activeUpdateVer),
                        "repoUrl" when LatchSupportLinks.IsAllowedRepoHttpsUrl(customUrl) => customUrl,
                        _ => null,
                    };
                    if (IsValidHttpsUrl(url))
                    {
                        OpenWithExplorerShell(url!);
                    }

                    break;
                }

                case "openConfigFolder":
                {
                    var folder = Path.GetDirectoryName(_services.Config.ConfigPath);
                    if (folder is not null && Directory.Exists(folder))
                    {
                        OpenWithExplorerShell(folder);
                    }

                    break;
                }

                case "openLogsFolder":
                {
                    Directory.CreateDirectory(LatchLog.DirectoryPath);
                    OpenWithExplorerShell(LatchLog.DirectoryPath);
                    break;
                }

                case "checkForUpdates":
                    _ = RunUpdateCheckAsync();
                    break;

                case "applyPendingUpdate":
                    _ = RunApplyUpdateAsync();
                    break;

                case "confirmRestartForUpdate":
                {
                    if (!_services.Updates.TryScheduleRestartToApplyUpdate(out var restartError))
                    {
                        SetStatus(restartError, "error");
                        PushState();
                        break;
                    }

                    _services.Controller.Persist();
                    (WpfApplication.Current as App)?.ReleaseSingleInstanceLock();
                    WpfApplication.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        (WpfApplication.Current.MainWindow as MainWindow)?.PrepareForExit();
                        WpfApplication.Current.Shutdown();
                    });
                    break;
                }

                case "saveUpdateSettings":
                {
                    var checkOnStartup = root.TryGetProperty("checkOnStartup", out var cos) && cos.GetBoolean();
                    _services.Updates.UpdateSettings(checkOnStartup);
                    PushState();
                    break;
                }

                case "saveRule":
                {
                    var exe = GetString(root, "exeName")?.Trim() ?? "";
                    if (string.IsNullOrWhiteSpace(exe))
                    {
                        break;
                    }

                    if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        exe += ".exe";
                    }

                    var originalExe = GetString(root, "originalExeName")?.Trim();
                    var exePath = GetString(root, "exePath")?.Trim();
                    if (string.IsNullOrWhiteSpace(exePath))
                    {
                        exePath = _services.AppIcons.ResolveForRule(exe, null).ExePath;
                    }

                    var presetName = GetString(root, "presetName") ?? "";
                    var monitorKey = GetString(root, "monitorKey");
                    if (string.IsNullOrWhiteSpace(monitorKey))
                    {
                        monitorKey = null;
                    }

                    int? targetZone = null;
                    if (root.TryGetProperty("targetZoneIndex", out var tz) && tz.ValueKind == JsonValueKind.Number)
                    {
                        targetZone = tz.GetInt32();
                    }

                    int? forceSeconds = null;
                    if (root.TryGetProperty("forceSeconds", out var fs) && fs.ValueKind == JsonValueKind.Number)
                    {
                        forceSeconds = fs.GetInt32();
                    }

                    var modeStr = GetString(root, "snapMode") ?? "soft";
                    var snapMode = modeStr.ToLowerInvariant() switch
                    {
                        "forceborderless" => AppSnapMode.ForceBorderless,
                        "none" => AppSnapMode.None,
                        _ => AppSnapMode.Soft,
                    };

                    var enabled = !root.TryGetProperty("enabled", out var en) || en.GetBoolean();
                    var flash = !root.TryGetProperty("flash", out var fl) || fl.GetBoolean();
                    var restore = !root.TryGetProperty("restoreOnClose", out var rc) || rc.GetBoolean();
                    var stealFocus = !root.TryGetProperty("stealFocus", out var sf) || sf.GetBoolean();
                    var delayMs = root.TryGetProperty("delayMs", out var dm) && dm.ValueKind == JsonValueKind.Number
                        ? Math.Max(0, dm.GetInt32())
                        : 0;
                    var triggerStr = GetString(root, "trigger") ?? "shown";
                    var trigger = triggerStr.ToLowerInvariant() switch
                    {
                        "focus" => AppRuleTrigger.Focus,
                        "restore" => AppRuleTrigger.Restore,
                        _ => AppRuleTrigger.Shown,
                    };
                    var exclude = new List<string>();
                    if (root.TryGetProperty("excludeExeNames", out var exArr) && exArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in exArr.EnumerateArray())
                        {
                            if (item.ValueKind == JsonValueKind.String)
                            {
                                var v = item.GetString()?.Trim();
                                if (!string.IsNullOrWhiteSpace(v))
                                {
                                    exclude.Add(v);
                                }
                            }
                        }
                    }

                    var savedRule = new AppLayoutRule
                    {
                        Enabled = enabled,
                        ExeName = exe,
                        ExePath = exePath,
                        PresetName = presetName,
                        MonitorKey = monitorKey,
                        TargetZoneIndex = targetZone,
                        ForceSeconds = forceSeconds,
                        SnapMode = snapMode,
                        Flash = flash,
                        RestoreOnClose = restore,
                        Trigger = trigger,
                        DelayMs = delayMs,
                        StealFocus = stealFocus,
                        ExcludeExeNames = exclude,
                    };
                    _services.Recipes.Upsert(savedRule, originalExe);
                    _services.Controller.Persist();
                    _services.Config.AdoptPrivilegedConfig();
                    _services.RecipeEngine.ApplyRuleToRunningWindows(savedRule);
                    var visual = _services.AppIcons.ResolveForRule(exe, exePath);
                    SetStatus($"Saved rule for {visual.AppName} ({exe}).", "success");
                    break;
                }

                case "tileAllWindows":
                {
                    var placed = _services.Snapper.TryTileAllOnMonitor(null, _services.Borderless);
                    SetStatus(placed > 0
                        ? $"Tiled {placed} window(s) into zones."
                        : "No windows to tile on this monitor.",
                        placed > 0 ? "success" : "info");
                    PushState();
                    break;
                }

                case "saveWorkspaceProfile":
                {
                    var name = GetString(root, "name")?.Trim();
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        break;
                    }

                    var placements = new List<WorkspacePlacement>();
                    foreach (var win in _services.Snapper.GetOpenSnappableWindows())
                    {
                        if (win.Monitor is null || WindowSnapper.IsLatchMainWindow(win.Hwnd))
                        {
                            continue;
                        }

                        if (!WindowPlacement.TryGetCenter(win.Hwnd, out var cx, out var cy))
                        {
                            continue;
                        }

                        var area = win.Monitor.WorkArea;
                        var layout = _services.Layouts.GetActive(win.Monitor.Key, area);
                        var leaves = RegionGeometry.Flatten(layout, area);
                        var zone = ZoneNavigation.IndexContainingPoint(leaves, cx, cy);
                        if (zone < 0)
                        {
                            continue;
                        }

                        placements.Add(new WorkspacePlacement
                        {
                            ExeName = win.ExeName,
                            MonitorKey = win.Monitor.Key,
                            ZoneIndex = zone,
                            PresetName = layout.Name,
                        });
                    }

                    _services.Workspaces.Upsert(new WorkspaceProfile
                    {
                        Name = name,
                        Placements = placements,
                    });
                    _services.Controller.Persist();
                    SetStatus($"Saved workspace profile '{name}' ({placements.Count} windows).", "success");
                    PushState();
                    break;
                }

                case "restoreWorkspaceProfile":
                {
                    var name = GetString(root, "name")?.Trim();
                    var profile = string.IsNullOrWhiteSpace(name) ? null : _services.Workspaces.Find(name);
                    if (profile is null)
                    {
                        SetStatus("Workspace profile not found.", "error");
                        break;
                    }

                    var restored = 0;
                    foreach (var placement in profile.Placements)
                    {
                        if (!string.IsNullOrWhiteSpace(placement.PresetName)
                            && !string.IsNullOrWhiteSpace(placement.MonitorKey))
                        {
                            try
                            {
                                _services.Layouts.ApplyPreset(placement.MonitorKey, placement.PresetName);
                            }
                            catch
                            {
                                // Preset may have been deleted.
                            }
                        }

                        var hwnd = _services.Snapper.GetOpenSnappableWindows()
                            .FirstOrDefault(w => string.Equals(w.ExeName, placement.ExeName, StringComparison.OrdinalIgnoreCase))
                            ?.Hwnd ?? IntPtr.Zero;
                        if (hwnd == IntPtr.Zero)
                        {
                            continue;
                        }

                        var monitor = !string.IsNullOrWhiteSpace(placement.MonitorKey)
                            ? _services.Monitors.FromKey(placement.MonitorKey)
                            : _services.Monitors.FromWindow(hwnd);
                        if (_services.Snapper.TrySnapOrForceToZoneIndex(
                                hwnd,
                                placement.ZoneIndex,
                                _services.Borderless,
                                monitor))
                        {
                            restored++;
                        }
                    }

                    _services.Controller.Persist();
                    SetStatus($"Restored workspace '{profile.Name}' ({restored} windows).", "success");
                    PushState();
                    break;
                }

                case "deleteWorkspaceProfile":
                {
                    var name = GetString(root, "name")?.Trim();
                    if (!string.IsNullOrWhiteSpace(name) && _services.Workspaces.Remove(name))
                    {
                        _services.Controller.Persist();
                        SetStatus($"Deleted workspace profile '{name}'.", "success");
                        PushState();
                    }

                    break;
                }

                case "browseExecutable":
                {
                    WpfApplication.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        try
                        {
                            var dialog = new WpfOpenFileDialog
                            {
                                Title = "Select Application or Game Executable",
                                Filter = "Applications (*.exe)|*.exe",
                                CheckFileExists = true,
                                Multiselect = false,
                            };

                            var owner = WpfApplication.Current?.MainWindow;
                            var accepted = owner is { IsVisible: true }
                                ? dialog.ShowDialog(owner)
                                : dialog.ShowDialog();

                            if (accepted == true && !string.IsNullOrWhiteSpace(dialog.FileName))
                            {
                                var info = _services.AppIcons.ResolveExecutableFile(dialog.FileName);
                                var evtJson = JsonSerializer.Serialize(new
                                {
                                    type = "exePicked",
                                    exeName = info.ExeName,
                                    exePath = info.ExePath ?? dialog.FileName,
                                    appName = info.AppName,
                                    iconDataUrl = info.IconDataUrl,
                                }, JsonOptions);
                                _postJsonToWeb(evtJson);
                                PushState();
                            }
                        }
                        catch (Exception dialogEx)
                        {
                            SetStatus($"Could not open file picker: {dialogEx.Message}", "error");
                        }
                    });
                    break;
                }

                case "exportLayouts":
                {
                    var package = LayoutPackageService.ExportCustomPresets(_services.Layouts);
                    var payload = JsonSerializer.Serialize(package, JsonOptions);
                    var evtJson = JsonSerializer.Serialize(new { type = "layoutExport", json = payload }, JsonOptions);
                    _postJsonToWeb(evtJson);
                    SetStatus(
                        package.Presets.Count > 0
                            ? $"Exported {package.Presets.Count} custom layout(s) as JSON."
                            : "No custom layouts to export — copied empty package.",
                        package.Presets.Count > 0 ? "success" : "info");
                    break;
                }

                case "importLayouts":
                {
                    var json = GetString(root, "json");
                    if (string.IsNullOrWhiteSpace(json))
                    {
                        PushToast("error", "Import JSON is empty.");
                        break;
                    }

                    try
                    {
                        var package = JsonSerializer.Deserialize<LatchLayoutPackage>(json, JsonOptions);
                        if (package is null || package.Presets.Count == 0)
                        {
                            PushToast("error", "No layouts found in JSON (schema latch-layout/v1).");
                            break;
                        }

                        var count = LayoutPackageService.ImportMerge(_services.Layouts, package);
                        _services.Controller.Persist();
                        SetStatus($"Imported {count} layout(s).", "success");
                    }
                    catch (JsonException)
                    {
                        PushToast("error", "Could not parse layout package JSON.");
                    }

                    break;
                }

                case "importFancyZones":
                {
                    var json = GetString(root, "json");
                    if (string.IsNullOrWhiteSpace(json))
                    {
                        PushToast("error", "FancyZones JSON is empty.");
                        break;
                    }

                    var result = FancyZonesImporter.TryImport(json);
                    if (!result.Success || result.Layout is null)
                    {
                        PushToast("error", result.ErrorMessage ?? "Could not import FancyZones layout.");
                        break;
                    }

                    var layout = result.Layout;
                    var baseName = layout.Name ?? "Imported FancyZones";
                    if (_services.Layouts.FindPreset(baseName) is not null)
                    {
                        layout = new RegionLayout
                        {
                            Name = _services.Layouts.NextUniquePresetName($"{baseName} (FZ)"),
                            Splits = layout.Splits,
                        };
                    }

                    _services.Layouts.AddOrReplacePreset(layout);
                    _services.Controller.Persist();
                    SetStatus($"Imported FancyZones layout “{layout.Name}”.", "success");
                    break;
                }

                case "removeRule":
                {
                    var exe = GetString(root, "exeName");
                    if (!string.IsNullOrWhiteSpace(exe) && _services.Recipes.RemoveByExe(exe))
                    {
                        _services.Controller.Persist();
                        _services.Config.AdoptPrivilegedConfig();
                        SetStatus($"Removed rule for {exe}.");
                    }

                    break;
                }
            }
        }
        catch (Exception ex)
        {
            SetStatus($"Action failed: {ex.Message}", "error");
        }
    }

    private static string? GetString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    private static string? TakeIconIfChanged(
        Dictionary<string, string> sent,
        string key,
        string? iconDataUrl)
    {
        if (string.IsNullOrEmpty(iconDataUrl))
        {
            sent.Remove(key);
            return iconDataUrl;
        }

        if (sent.TryGetValue(key, out var previous)
            && string.Equals(previous, iconDataUrl, StringComparison.Ordinal))
        {
            return null;
        }

        sent[key] = iconDataUrl;
        return iconDataUrl;
    }

    private static string FormatHwnd(IntPtr hwnd) =>
        hwnd.ToInt64().ToString(CultureInfo.InvariantCulture);

    private static IntPtr ParseHwnd(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var raw)
            ? (IntPtr)raw
            : IntPtr.Zero;

    private static bool IsValidHttpsUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static void OpenWithExplorerShell(string target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Contains('"'))
        {
            return;
        }

        var explorerPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "explorer.exe");
        Process.Start(new ProcessStartInfo
        {
            FileName = File.Exists(explorerPath) ? explorerPath : "explorer.exe",
            Arguments = $"\"{target}\"",
            UseShellExecute = false,
        });
    }

    private static string DescribeAspect(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return "";
        }

        var actual = (double)width / height;
        var closest = CommonAspectRatios.All
            .OrderBy(r => Math.Abs(actual - r.Value))
            .First();
        if (Math.Abs(actual - closest.Value) <= 0.04)
        {
            return closest.Name;
        }

        return $"{actual:0.##}:1";
    }

    private static string FriendlyStatus(string text)
    {
        if (text.Contains("exclusive fullscreen", StringComparison.OrdinalIgnoreCase))
        {
            return "Looks like exclusive fullscreen — switch the game to Borderless Windowed, then try Force Borderless again.";
        }

        if (text.Contains("elevated", StringComparison.OrdinalIgnoreCase))
        {
            return "That app may be running as Administrator. Launch Latch as Administrator to control it.";
        }

        if (text.Contains("Pin cleared", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Re-assert finished", StringComparison.OrdinalIgnoreCase))
        {
            return "Finished forcing window size.";
        }

        return text;
    }

    private async Task RunUpdateCheckAsync()
    {
        PushState();
        var message = await Task.Run(() => _services.Updates.CheckForUpdatesAsync()).ConfigureAwait(true);
        _statusText = FriendlyStatus(message);
        PushState();

        var readyVer = _services.Updates.ReadyToRestartVersion;
        var pendingVer = _services.Updates.PendingVersion;
        if (!string.IsNullOrEmpty(readyVer))
        {
            PushUpdateEvent("updateReadyToRestart", readyVer);
        }
        else if (!string.IsNullOrEmpty(pendingVer))
        {
            PushUpdateEvent("updateAvailable", pendingVer);
        }
        else if (message.StartsWith("Update check failed", StringComparison.OrdinalIgnoreCase))
        {
            PushToast("error", _statusText);
        }
        else if (LatchUpdateService.IsExpectedUnavailableFeed(message))
        {
            PushToast("info", _statusText);
        }
        else if (message.StartsWith("You're on the latest", StringComparison.OrdinalIgnoreCase))
        {
            PushToast("success", _statusText);
        }
        else
        {
            PushToast("info", _statusText);
        }
    }

    private async Task RunApplyUpdateAsync()
    {
        PushState();
        var lastReportedPct = -5;
        var lastReportedTicks = 0L;

        var result = await Task.Run(() => _services.Updates.DownloadAndStageAsync(p =>
        {
            var now = Environment.TickCount64;
            if (p is not (0 or 100) && Math.Abs(p - lastReportedPct) < 2 && now - lastReportedTicks < 90)
            {
                return;
            }

            lastReportedPct = p;
            lastReportedTicks = now;
            WpfApplication.Current?.Dispatcher.BeginInvoke(PushState);
        })).ConfigureAwait(true);

        _statusText = FriendlyStatus(result.Message);
        PushState();

        if (result is { Staged: true, ReadyVersion: { Length: > 0 } readyVer })
        {
            PushUpdateEvent("updateReadyToRestart", readyVer);
        }
        else if (!result.Staged)
        {
            PushToast("error", _statusText);
        }
    }

    private static string ResolveAppVersion()
    {
        var assembly = typeof(WebUiBridge).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            // Strip Source Link / commit metadata if present (e.g. "1.0.0+abc123").
            var plus = informational.IndexOf('+');
            return plus >= 0 ? informational[..plus] : informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "1.0.1";
    }
}
