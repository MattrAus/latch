using System.IO;
using System.Windows.Threading;
using Latch.App.Cli;
using Latch.App.Native;
using Latch.App.Services;
using Latch.Core.Config;
using Velopack;

namespace Latch.App;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = @"Local\Latch.SingleInstance.v1";

    private Mutex? _instanceMutex;
    private bool _ownsMutex;
    private AppServices? _services;

    [STAThread]
    private static void Main(string[] args)
    {
#if DEBUG
        DebugEnvLoader.EnsureLoaded();
#endif
        // Headless CLI that must not start the WPF UI / Velopack host loop.
        if (LatchCli.TryHandleEarly(args))
        {
            return;
        }

        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ =>
            {
                try
                {
                    new StartupElevationService().ApplyStartupRegistration(
                        startWithWindows: false,
                        alwaysRunAsAdmin: false,
                        out string? _unused);
                }
                catch
                {
                    // Best-effort cleanup on uninstall.
                }

                try
                {
                    var brandDir = LatchShellBrandIcon.BrandDirectory;
                    if (Directory.Exists(brandDir))
                    {
                        foreach (var ico in Directory.EnumerateFiles(brandDir, "brand*.ico"))
                        {
                            try { File.Delete(ico); } catch { /* ignore */ }
                        }
                    }
                }
                catch
                {
                    // Best-effort brand.ico cleanup.
                }

                try
                {
                    // Uninstall only. Velopack auto-update uses --veloapp-updated and never runs this callback.
                    UserDataCleanup.CleanupAfterUninstall(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
                }
                catch
                {
                    // Best-effort WebView2 cache cleanup. Roaming config is kept.
                }
            })
            .Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    public void ReleaseSingleInstanceLock()
    {
        if (_instanceMutex is null)
        {
            return;
        }

        try
        {
            if (_ownsMutex)
            {
                _instanceMutex.ReleaseMutex();
                _ownsMutex = false;
            }
        }
        catch
        {
            // Ignore thread-affinity edge cases during shutdown.
        }
        finally
        {
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }
    }

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        base.OnStartup(e);

        var isElevatedRelaunch = e.Args.Contains(
            StartupElevationService.ElevatedRelaunchArg,
            StringComparer.OrdinalIgnoreCase);

        if (!TryAcquireSingleInstanceLock(waitForRelaunch: isElevatedRelaunch))
        {
            // Another Latch instance (possibly elevated in the system tray) is already running.
            // Wake its MainWindow and exit cleanly without duplicating hooks/hotkeys or prompting UAC.
            if (global::Latch.App.MainWindow.ShowMainWindowMessage != 0)
            {
                NativeMethods.PostMessage(
                    (IntPtr)NativeMethods.HWND_BROADCAST,
                    global::Latch.App.MainWindow.ShowMainWindowMessage,
                    IntPtr.Zero,
                    IntPtr.Zero);
            }

            Shutdown();
            return;
        }

        LatchLog.Initialize();
        LatchLog.Info("Latch starting.");
        RegisterCrashHandlers();

        _services = new AppServices();
        GitHubTokenStore.DeleteLegacyTokenFileIfPresent();
        if (!string.IsNullOrWhiteSpace(_services.Config.LastLoadNotice))
        {
            LatchLog.Warn(_services.Config.LastLoadNotice);
        }

        var general = _services.Config.General;

        // Auto-elevate on manual launches when the user opted into Always Run as Administrator.
        if (general.FirstRunCompleted
            && general.AlwaysRunAsAdmin
            && !_services.StartupElevation.IsElevated
            && !isElevatedRelaunch)
        {
            ReleaseSingleInstanceLock();
            if (_services.StartupElevation.TryStartElevatedInstance(e.Args))
            {
                _services.Dispose();
                _services = null;
                Shutdown();
                return;
            }

            // User cancelled UAC; re-acquire lock and continue in standard mode.
            _ = TryAcquireSingleInstanceLock(waitForRelaunch: false);
        }

        // Ensure Windows startup registration (Registry Run vs Highest Logon Task) stays in sync.
        if (general.FirstRunCompleted && general.StartWithWindows)
        {
            _services.StartupElevation.ApplyStartupRegistration(
                startWithWindows: true,
                alwaysRunAsAdmin: general.AlwaysRunAsAdmin,
                out _);
        }

        var startMinimized = general.FirstRunCompleted
                             && e.Args.Contains(
                                 StartupElevationService.MinimizedArg,
                                 StringComparer.OrdinalIgnoreCase);

        var main = new MainWindow(_services);
        MainWindow = main;
        if (!startMinimized)
        {
            main.Show();
        }

        _services.StartUi(main);
        if (e.Args.Contains(
                StartupElevationService.FlashLayoutsAfterSetupArg,
                StringComparer.OrdinalIgnoreCase))
        {
            _services.Controller.FlashActiveLayouts();
        }

        _ = _services.Telemetry.RecordStartupOrTransitionAsync();
        _ = main.RunStartupUpdateCheckAsync();

        if (LatchCli.WantsDeferredCommand(e.Args))
        {
            LatchCli.RunDeferred(_services, e.Args);
        }
    }

    private bool TryAcquireSingleInstanceLock(bool waitForRelaunch)
    {
        var deadline = DateTime.UtcNow + (waitForRelaunch ? TimeSpan.FromSeconds(4) : TimeSpan.Zero);
        while (true)
        {
            Mutex? candidate = null;
            try
            {
                candidate = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
                if (createdNew)
                {
                    _instanceMutex = candidate;
                    _ownsMutex = true;
                    return true;
                }

                try
                {
                    if (candidate.WaitOne(0, exitContext: false))
                    {
                        _instanceMutex = candidate;
                        _ownsMutex = true;
                        return true;
                    }
                }
                catch (AbandonedMutexException)
                {
                    _instanceMutex = candidate;
                    _ownsMutex = true;
                    return true;
                }

                candidate.Dispose();
            }
            catch (UnauthorizedAccessException)
            {
                // Mutex exists and is owned by an elevated Latch instance — another instance is running!
                candidate?.Dispose();
            }

            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }

            Thread.Sleep(100);
        }
    }

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        LatchLog.Info("Latch exiting.");
        _services?.Dispose();
        ReleaseSingleInstanceLock();
        base.OnExit(e);
    }

    private void RegisterCrashHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LatchLog.Error("Unhandled UI exception.", e.Exception);
        try
        {
            System.Windows.MessageBox.Show(
                "Latch hit an unexpected error and will keep running in the tray. Details were written to the logs folder.",
                "Latch",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
        }
        catch
        {
            // Ignore UI failures while reporting.
        }

        e.Handled = true;
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        LatchLog.Error(
            e.IsTerminating ? "Fatal unhandled exception." : "Unhandled exception.",
            e.ExceptionObject as Exception);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LatchLog.Error("Unobserved task exception.", e.Exception);
        e.SetObserved();
    }
}
