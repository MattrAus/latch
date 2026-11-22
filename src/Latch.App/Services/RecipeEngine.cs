using System.Windows.Threading;
using Latch.App.Native;
using Latch.Core.Layout;
using Latch.Core.Recipes;
using Latch.Core.Regions;

namespace Latch.App.Services;

public sealed class RecipeEngine
{
    private static readonly TimeSpan LaunchRetryDelay = TimeSpan.FromMilliseconds(1500);

    private readonly RecipeStore _store;
    private readonly LayoutSession _layouts;
    private readonly MonitorService _monitors;
    private readonly HighlightService _highlight;
    private readonly WindowSnapper _snapper;
    private readonly BorderlessForceService _borderless;
    private readonly ConfigService _config;
    private readonly Dictionary<IntPtr, LayoutSnapshot> _restore = [];
    private readonly HashSet<IntPtr> _launchRetryScheduled = [];

    public RecipeEngine(
        RecipeStore store,
        LayoutSession layouts,
        MonitorService monitors,
        HighlightService highlight,
        WindowSnapper snapper,
        BorderlessForceService borderless,
        ConfigService config)
    {
        _store = store;
        _layouts = layouts;
        _monitors = monitors;
        _highlight = highlight;
        _snapper = snapper;
        _borderless = borderless;
        _config = config;
    }

    public event Action<string>? StatusChanged;

    public void Handle(WindowLifecycleEvent evt)
    {
        switch (evt.Kind)
        {
            case WindowLifecycleKind.Shown:
                OnShown(evt.Hwnd);
                break;
        // Only Destroyed unpins; transient Hide/Cloaked events during resolution or Alt+Tab transitions
        // should NOT drop a "Pin while open" hold on a running game!
            case WindowLifecycleKind.Destroyed:
                OnGone(evt.Hwnd);
                _snapper.NotifyWindowDestroyed(evt.Hwnd);
                _borderless.NotifyWindowDestroyed(evt.Hwnd);
                break;
            case WindowLifecycleKind.Hidden:
                OnGone(evt.Hwnd);
                break;
            case WindowLifecycleKind.Maximized:
                _snapper.TrySnapMaximizedWindow(evt.Hwnd);
                break;
        }
    }

    private void OnShown(IntPtr hwnd)
    {
        var exe = ProcessPathResolver.TryGetExeName(hwnd);
        var rule = _store.FindByExe(exe);
        if (rule is null)
        {
            return;
        }

        var monitor = ResolveMonitor(hwnd, rule.MonitorKey);
        if (monitor is null)
        {
            return;
        }

        ApplyRule(hwnd, rule, monitor, flash: true, scheduleRetry: true);
    }

    private void ApplyRule(
        IntPtr hwnd,
        AppLayoutRule rule,
        MonitorInfoDto monitor,
        bool flash,
        bool scheduleRetry)
    {
        var changesLayout = !string.IsNullOrWhiteSpace(rule.PresetName);
        if (changesLayout && rule.RestoreOnClose && !_restore.ContainsKey(hwnd))
        {
            _restore[hwnd] = new LayoutSnapshot(monitor.Key, _layouts.GetActive(monitor.Key, monitor.WorkArea));
        }

        try
        {
            var applied = changesLayout
                ? _layouts.ApplyPreset(monitor.Key, rule.PresetName)
                : _layouts.GetActive(monitor.Key, monitor.WorkArea);

            if (flash && rule.Flash)
            {
                _highlight.FlashLayout(monitor, applied);
            }

            switch (rule.SnapMode)
            {
                case AppSnapMode.ForceBorderless:
                {
                    var duration = ResolveForceDuration(rule);
                    _borderless.TryForceWindow(hwnd, duration, rule.TargetZoneIndex, monitor);
                    break;
                }
                case AppSnapMode.Soft:
                {
                    // Soft when possible; Force Borderless for Shipping / borderless games that ignore SetWindowPos.
                    if (rule.TargetZoneIndex is int idx)
                    {
                        _snapper.TrySnapOrForceToZoneIndex(
                            hwnd,
                            idx,
                            _borderless,
                            monitor,
                            ResolveForceDuration(rule));
                    }
                    else
                    {
                        var resistant = BorderlessForceService.LooksSoftResistant(hwnd);
                        var mode = resistant
                            ? WindowSnapper.PlacementMode.FullMonitor
                            : WindowSnapper.PlacementMode.WorkArea;
                        if (resistant
                            || !_snapper.TrySnapToPointRegion(hwnd, useCursor: false, mode))
                        {
                            _borderless.TryForceWindow(
                                hwnd,
                                ResolveForceDuration(rule),
                                zoneIndex: null,
                                monitor);
                        }
                    }

                    break;
                }
                case AppSnapMode.None:
                    break;
            }

            var exe = ProcessPathResolver.TryGetExeName(hwnd) ?? rule.ExeName;
            StatusChanged?.Invoke($"Applied '{applied.Name}' for {exe}.");

            if (scheduleRetry
                && rule.SnapMode is AppSnapMode.Soft or AppSnapMode.ForceBorderless)
            {
                ScheduleLaunchRetry(hwnd, rule);
            }
        }
        catch (ArgumentException ex)
        {
            StatusChanged?.Invoke(ex.Message);
        }
    }

    /// <summary>
    /// Immediately applies <paramref name="rule"/> to any matching open windows (e.g. when saving or
    /// switching a rule to Force while the game is already running).
    /// </summary>
    public void ApplyRuleToRunningWindows(AppLayoutRule rule)
    {
        if (string.IsNullOrWhiteSpace(rule.ExeName))
        {
            return;
        }

        var matched = new List<IntPtr>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!WindowSnapper.IsSnappable(hwnd))
            {
                return true;
            }

            var root = WindowPlacement.GetRoot(hwnd);
            var exe = ProcessPathResolver.TryGetExeName(root);
            if (exe is not null && string.Equals(exe, rule.ExeName, StringComparison.OrdinalIgnoreCase))
            {
                matched.Add(root);
            }

            return true;
        }, IntPtr.Zero);

        foreach (var hwnd in matched.Distinct())
        {
            if (rule.SnapMode != AppSnapMode.ForceBorderless && _borderless.IsWindowPinned(hwnd))
            {
                _borderless.RemovePin(hwnd);
            }

            var monitor = ResolveMonitor(hwnd, rule.MonitorKey);
            if (monitor is not null)
            {
                ApplyRule(hwnd, rule, monitor, flash: false, scheduleRetry: false);
            }
        }
    }

    private static TimeSpan ResolveForceDuration(AppLayoutRule rule) =>
        rule.ForceSeconds switch
        {
            0 => Timeout.InfiniteTimeSpan,
            int s when s > 0 => TimeSpan.FromSeconds(s),
            _ => rule.SnapMode == AppSnapMode.ForceBorderless
                ? Timeout.InfiniteTimeSpan
                : BorderlessForceService.DefaultReassertDuration,
        };

    private void ScheduleLaunchRetry(IntPtr hwnd, AppLayoutRule rule)
    {
        hwnd = WindowPlacement.GetRoot(hwnd);
        if (!_launchRetryScheduled.Add(hwnd))
        {
            return;
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            _launchRetryScheduled.Remove(hwnd);
            return;
        }

        var timer = new DispatcherTimer { Interval = LaunchRetryDelay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _launchRetryScheduled.Remove(hwnd);
            if (!NativeMethods.IsWindow(hwnd) || !WindowSnapper.IsSnappable(hwnd))
            {
                return;
            }

            var monitor = ResolveMonitor(hwnd, rule.MonitorKey);
            if (monitor is null)
            {
                return;
            }

            // Games often finish going borderless after the first SHOW; re-apply without a second flash.
            ApplyRule(hwnd, rule, monitor, flash: false, scheduleRetry: false);
        };
        timer.Start();
    }

    private void OnGone(IntPtr hwnd)
    {
        _launchRetryScheduled.Remove(WindowPlacement.GetRoot(hwnd));
        if (!_restore.Remove(hwnd, out var snapshot))
        {
            return;
        }

        var monitor = _monitors.FromKey(snapshot.MonitorKey);
        var defaultName = _config.GetDefaultLayoutName(snapshot.MonitorKey);
        RegionLayout restoreLayout;
        string statusMessage;

        if (!string.IsNullOrWhiteSpace(defaultName)
            && _layouts.FindPreset(defaultName) is { } defaultLayout)
        {
            restoreLayout = defaultLayout;
            _layouts.SetActive(snapshot.MonitorKey, defaultLayout);
            statusMessage = $"Restored default layout '{defaultLayout.Name}' after window closed.";
        }
        else
        {
            restoreLayout = snapshot.Layout;
            _layouts.SetActive(snapshot.MonitorKey, snapshot.Layout);
            statusMessage = $"Restored layout '{snapshot.Layout.Name}' after window closed.";
        }

        if (monitor is not null)
        {
            _highlight.FlashLayout(monitor, restoreLayout, TimeSpan.FromMilliseconds(600));
        }

        StatusChanged?.Invoke(statusMessage);
    }

    private MonitorInfoDto? ResolveMonitor(IntPtr hwnd, string? monitorKey)
    {
        if (!string.IsNullOrWhiteSpace(monitorKey))
        {
            return _monitors.FromKey(monitorKey) ?? _monitors.FromWindow(hwnd);
        }

        return _monitors.FromWindow(hwnd);
    }

    private sealed record LayoutSnapshot(string MonitorKey, RegionLayout Layout);
}
