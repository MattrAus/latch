using Latch.App.Native;
using Latch.App.Services;
using Latch.Core.Layout;
using Latch.Core.Recipes;
using Latch.Core.Regions;

namespace Latch.App;

public sealed class AppServices : IDisposable
{
    public LayoutSession Layouts { get; } = new();
    public RecipeStore Recipes { get; } = new();
    public WorkspaceProfileStore Workspaces { get; } = new();
    public MonitorService Monitors { get; } = new();
    public ConfigService Config { get; } = new();
    public LatchUpdateService Updates { get; }
    public StartupElevationService StartupElevation { get; } = new();
    public TelemetryService Telemetry { get; }
    public WindowsThemeService Theme { get; } = new();
    public AppIconCache AppIcons { get; }
    public HighlightService Highlight { get; }
    public WindowSnapAnimator SnapAnimator { get; }
    public WindowSnapper Snapper { get; }
    public BorderlessForceService Borderless { get; }
    public LayoutController Controller { get; }
    public WinEventHub WinEvents { get; } = new();
    public RecipeEngine RecipeEngine { get; }
    public SpatialMemoryService SpatialMemory { get; }
    public DragSnapService DragSnap { get; }
    public CaptionSnapFlyoutService CaptionSnapFlyout { get; }
    public WinArrowSnapService WinArrowSnap { get; }
    public WindowReconcileService Reconcile { get; }
    public TrayService? Tray { get; private set; }
    public HotkeyService? Hotkeys { get; private set; }
    public MonitorLivePreviewService LivePreview { get; }

    public AppServices()
    {
        AppIcons = new AppIconCache(Theme);
        Updates = new LatchUpdateService(Config);
        LivePreview = new MonitorLivePreviewService(Monitors);
        Config.ApplyTo(Layouts, Recipes, Workspaces);
        Config.SyncWindowsSnapLayoutsPolicy();
        // Prefer each monitor's pinned Default over any stale Auto / last-active layout.
        ApplyDefaultLayouts();
        Telemetry = new TelemetryService(Config, Monitors, Layouts, Recipes);

        Highlight = new HighlightService(Monitors, Layouts, Config, Theme);
        SnapAnimator = new WindowSnapAnimator(Config);
        Snapper = new WindowSnapper(Layouts, Monitors, Config, SnapAnimator);
        SpatialMemory = new SpatialMemoryService(Config);
        Snapper.SpatialMemory = SpatialMemory;
        Borderless = new BorderlessForceService(Layouts, Monitors, SnapAnimator, Snapper);
        Controller = new LayoutController(Layouts, Monitors, Highlight, Config, Recipes, Theme, Workspaces);
        LivePreview.AttachSources(Layouts, () => Snapper.GetOpenSnappableWindows());
        RecipeEngine = new RecipeEngine(Recipes, Layouts, Monitors, Highlight, Snapper, Borderless, Config);
        DragSnap = new DragSnapService(Layouts, Monitors, Highlight, Snapper, Borderless, Config, SpatialMemory);
        RecipeEngine.AttachDragSnap(DragSnap);
        CaptionSnapFlyout = new CaptionSnapFlyoutService(Layouts, Monitors, Snapper, Borderless, Config, Theme);
        WinArrowSnap = new WinArrowSnapService(Config, Snapper, Borderless, WinEvents);
        Reconcile = new WindowReconcileService(WinEvents, RecipeEngine);
        Monitors.Changed += OnMonitorsChanged;
    }

    private void OnMonitorsChanged() => ApplyDefaultLayouts();

    public void HandleDisplayResume(string reason) => HandleDisplayTopologyChanged(reason);

    public void HandleDisplayTopologyChanged(string reason)
    {
        LatchLog.Info($"Display topology: {reason}");
        var before = Monitors.Snapshot();
        Monitors.Invalidate();
        var after = Monitors.Snapshot();
        var change = DisplayTopology.Diff(before, after);
        if (change.HasChanges)
        {
            LatchLog.Info(
                $"Monitors removed=[{string.Join(",", change.RemovedKeys)}] added=[{string.Join(",", change.AddedKeys)}] resized=[{string.Join(",", change.ResizedKeys)}]");
        }

        Layouts.DropInactiveMonitors(after.Select(m => m.Key));
        ApplyDefaultLayouts();
        DragSnap.CancelActiveDrag();
        CaptionSnapFlyout.DismissForDisplayChange();
        Controller.RefreshAfterDisplayChange();
        Hotkeys?.RefreshAfterResume();
    }

    /// <summary>
    /// Activates each monitor's pinned Default layout when one is set.
    /// </summary>
    private void ApplyDefaultLayouts()
    {
        foreach (var monitor in Monitors.GetMonitors())
        {
            var defaultName = Config.GetDefaultLayoutName(monitor.Key);
            if (!string.IsNullOrWhiteSpace(defaultName) && Layouts.FindPreset(defaultName) is { } preset)
            {
                Layouts.SetActive(monitor.Key, preset);
            }
        }
    }

    public void StartUi(MainWindow mainWindow)
    {
        Tray = new TrayService(Controller, Snapper, Borderless, WinEvents, Theme, Monitors);
        Hotkeys = new HotkeyService(Controller, Snapper, Borderless, Monitors, WinEvents, Config, WinArrowSnap);
        Hotkeys.Register(mainWindow);
        mainWindow.AttachHotkeyEvents(Hotkeys);
        WinArrowSnap.Start();

        if (!Config.PrivilegedActionsTrusted)
        {
            mainWindow.SetStatus(
                "Rules and custom shortcuts are paused. Save Preferences or a rule in this elevated window to resume them.");
        }
        else if (Hotkeys.UnavailableCount > 0)
        {
            mainWindow.SetStatus(
                "Some shortcuts couldn't register — open Shortcuts to change bindings (exit any extra Latch instance).");
        }

        if (!string.IsNullOrWhiteSpace(Config.LastLoadNotice))
        {
            LatchLog.Warn(Config.LastLoadNotice);
            mainWindow.SetStatus(Config.LastLoadNotice);
        }

        Borderless.StatusChanged += statusText =>
            mainWindow.Dispatcher.Invoke(() => mainWindow.SetStatus(statusText));
        RecipeEngine.StatusChanged += statusText =>
            mainWindow.Dispatcher.Invoke(() => mainWindow.SetStatus(statusText));
        DragSnap.StatusChanged += statusText =>
            mainWindow.Dispatcher.Invoke(() => mainWindow.SetStatus(statusText));
        CaptionSnapFlyout.StatusChanged += statusText =>
            mainWindow.Dispatcher.Invoke(() => mainWindow.SetStatus(statusText));
        Hotkeys.StatusChanged += statusText =>
            mainWindow.Dispatcher.Invoke(() => mainWindow.SetStatus(statusText));
        WinArrowSnap.StatusChanged += statusText =>
            mainWindow.Dispatcher.Invoke(() => mainWindow.SetStatus(statusText));

        WinEvents.Lifecycle += SnapAnimator.Handle;
        WinEvents.Lifecycle += RecipeEngine.Handle;
        WinEvents.Lifecycle += DragSnap.Handle;
        WinEvents.Lifecycle += CaptionSnapFlyout.Handle;
        DragSnap.DragActiveChanged += active =>
            mainWindow.Dispatcher.BeginInvoke(() => mainWindow.SetLivePreviewPausedForDrag(active));
        WinEvents.Lifecycle += evt =>
        {
            if (evt.Kind is WindowLifecycleKind.Shown
                or WindowLifecycleKind.Destroyed
                or WindowLifecycleKind.Foreground
                or WindowLifecycleKind.MoveSizeEnd)
            {
                mainWindow.Dispatcher.BeginInvoke(mainWindow.NotifyWindowsChanged);
            }
        };

        WinEvents.Start();
        Reconcile.Start();
        AppIcons.StartBackgroundDiscovery();
        Highlight.WarmPrimaryDragHover();
    }

    public void Dispose()
    {
        Monitors.Changed -= OnMonitorsChanged;
        Controller.Persist();
        WinEvents.Lifecycle -= SnapAnimator.Handle;
        WinEvents.Lifecycle -= RecipeEngine.Handle;
        WinEvents.Lifecycle -= DragSnap.Handle;
        WinEvents.Lifecycle -= CaptionSnapFlyout.Handle;
        Reconcile.Dispose();
        DragSnap.Dispose();
        CaptionSnapFlyout.Dispose();
        WinArrowSnap.Dispose();
        SnapAnimator.Dispose();
        WinEvents.Dispose();
        Hotkeys?.Dispose();
        Tray?.Dispose();
        Borderless.Dispose();
        Highlight.Dispose();
        Telemetry.Dispose();
        Theme.Dispose();
        LivePreview.Dispose();
    }
}
