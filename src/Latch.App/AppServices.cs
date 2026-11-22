using Latch.App.Native;
using Latch.App.Services;
using Latch.Core.Layout;
using Latch.Core.Recipes;

namespace Latch.App;

public sealed class AppServices : IDisposable
{
    public LayoutSession Layouts { get; } = new();
    public RecipeStore Recipes { get; } = new();
    public MonitorService Monitors { get; } = new();
    public ConfigService Config { get; } = new();
    public GitHubTokenStore GitHubToken { get; } = new();
    public LatchUpdateService Updates { get; }
    public StartupElevationService StartupElevation { get; } = new();
    public TelemetryService Telemetry { get; }
    public WindowsThemeService Theme { get; } = new();
    public AppIconCache AppIcons { get; } = new();
    public HighlightService Highlight { get; }
    public WindowSnapAnimator SnapAnimator { get; }
    public WindowSnapper Snapper { get; }
    public BorderlessForceService Borderless { get; }
    public LayoutController Controller { get; }
    public WinEventHub WinEvents { get; } = new();
    public RecipeEngine RecipeEngine { get; }
    public DragSnapService DragSnap { get; }
    public CaptionSnapFlyoutService CaptionSnapFlyout { get; }
    public WinArrowSnapService WinArrowSnap { get; }
    public WindowReconcileService Reconcile { get; }
    public TrayService? Tray { get; private set; }
    public HotkeyService? Hotkeys { get; private set; }

    public AppServices()
    {
        Updates = new LatchUpdateService(Config, GitHubToken);
        Config.ApplyTo(Layouts, Recipes);
        Telemetry = new TelemetryService(Config, Monitors, Layouts, Recipes);

        Highlight = new HighlightService(Monitors, Layouts, Config, Theme);
        SnapAnimator = new WindowSnapAnimator(Config);
        Snapper = new WindowSnapper(Layouts, Monitors, Config, SnapAnimator);
        Borderless = new BorderlessForceService(Layouts, Monitors, SnapAnimator, Snapper);
        Controller = new LayoutController(Layouts, Monitors, Highlight, Config, Recipes, Theme);
        RecipeEngine = new RecipeEngine(Recipes, Layouts, Monitors, Highlight, Snapper, Borderless, Config);
        DragSnap = new DragSnapService(Layouts, Monitors, Highlight, Snapper, Borderless, Config);
        CaptionSnapFlyout = new CaptionSnapFlyoutService(Layouts, Monitors, Snapper, Borderless, Config, Theme);
        WinArrowSnap = new WinArrowSnapService(Config, Snapper, Borderless, WinEvents);
        Reconcile = new WindowReconcileService(WinEvents, RecipeEngine);
    }

    public void StartUi(MainWindow mainWindow)
    {
        Tray = new TrayService(Controller, Snapper, Borderless, Config, WinEvents, Theme);
        Hotkeys = new HotkeyService(Controller, Snapper, Borderless, Monitors, WinEvents, Config, WinArrowSnap);
        Hotkeys.Register(mainWindow);
        mainWindow.AttachHotkeyEvents(Hotkeys);
        WinArrowSnap.Start();

        if (Hotkeys.UnavailableCount > 0)
        {
            mainWindow.SetStatus(
                "Some shortcuts couldn't register — open Shortcuts to change bindings (exit any extra Latch instance).");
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
    }

    public void Dispose()
    {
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
    }
}
