using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Latch.App.Native;
using Latch.App.Services;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using DrawingColor = System.Drawing.Color;
using DrawingIcon = System.Drawing.Icon;
using MediaColor = System.Windows.Media.Color;
using WpfDpiChangedEventArgs = System.Windows.DpiChangedEventArgs;

namespace Latch.App;

public partial class MainWindow : Window
{
    internal static readonly uint ShowMainWindowMessage =
        NativeMethods.RegisterWindowMessage("Latch.ShowMainWindow.v1");

    private const string VirtualHost = "appassets.latch.local";
    /// <summary>Unified 40px Win11 title-bar + top navigation strip.</summary>
    private const double TitlebarHeightDip = 40.0;
    private const double ResizeBorderDip = 6.0;
    private const int WM_SETICON = 0x0080;
    private const int ICON_SMALL = 0;
    private const int ICON_BIG = 1;
    private const int ICON_SMALL2 = 2;

    private static readonly MediaColor DarkBackdropMedia = MediaColor.FromRgb(32, 32, 32);
    private static readonly MediaColor LightBackdropMedia = MediaColor.FromRgb(243, 243, 243);
    private static readonly DrawingColor DarkBackdropDrawing = DrawingColor.FromArgb(255, 32, 32, 32);
    private static readonly DrawingColor LightBackdropDrawing = DrawingColor.FromArgb(255, 243, 243, 243);

    private readonly AppServices _services;
    private readonly WebUiBridge _bridge;
    private CoreWebView2Environment? _webEnvironment;
    private readonly Dictionary<string, MemoryStream> _previewStreams = new(StringComparer.OrdinalIgnoreCase);
    private HwndSource? _hwndSource;
    private DispatcherTimer? _displayChangeDebounce;
    private DispatcherTimer? _windowsChangedDebounce;
    private DispatcherTimer? _livePreviewTimer;
    private bool _livePreviewRequested;
    private bool _livePreviewPausedForDrag;
    private string _pendingDisplayChangeReason = "display change";
    private bool _webReady;
    private bool _allowClose;
    private volatile bool _isMaximized;
    private volatile bool _isWindowActive = true;
    private bool _micaEnabled;
    private string _webThemeMode = "system";
    private bool _effectiveIsDark;
    private DrawingIcon? _nativeBigIcon;
    private DrawingIcon? _nativeSmallIcon;

    public MainWindow(AppServices services)
    {
        _services = services;
        _bridge = new WebUiBridge(
            services,
            PostJsonToWeb,
            OnWebThemeSynced,
            () => _isMaximized,
            OnWindowControlRequested,
            () => _isWindowActive,
            () => _micaEnabled,
            SetLivePreviewEnabled);
        InitializeComponent();
        ApplyLatchIcon();

        _effectiveIsDark = _services.Theme.IsDarkTheme;
        ApplyWindowChrome(_effectiveIsDark);

        _services.Theme.AttachWindow(this);

        _services.Theme.Changed += OnSystemThemeChanged;
        _services.Layouts.Changed += () => Dispatcher.BeginInvoke(() => _bridge.PushState());
        _services.Monitors.Changed += () => Dispatcher.BeginInvoke(() => _bridge.PushState());
        _services.AppIcons.CatalogUpdated += () => Dispatcher.BeginInvoke(() =>
        {
            _bridge.InvalidateSentIcons();
            _bridge.PushState();
        });
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        DpiChanged += OnWindowDpiChanged;

        Loaded += OnLoadedAsync;
        Closed += (_, _) =>
        {
            WindowSnapper.SetLatchMainWindowHwnd(IntPtr.Zero);
            _services.Theme.Changed -= OnSystemThemeChanged;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            DpiChanged -= OnWindowDpiChanged;
            if (_displayChangeDebounce is not null)
            {
                _displayChangeDebounce.Stop();
                _displayChangeDebounce.Tick -= OnDisplayChangeDebounceTick;
                _displayChangeDebounce = null;
            }

            StopLivePreviewTimer();

            ReleaseNativeIcons();
            if (_hwndSource is not null)
            {
                _hwndSource.RemoveHook(WindowChromeHitTestHook);
                _hwndSource.RemoveHook(DisplayTopologyHook);
                _hwndSource = null;
            }
        };
    }

    public void PrepareForExit() => _allowClose = true;

    public void AttachHotkeyEvents(HotkeyService hotkeys) => _bridge.AttachHotkeyEvents(hotkeys);

    public void SetStatus(string text) => _bridge.SetStatus(text);

    public void NotifyWindowsChanged()
    {
        if (!IsVisible || !_webReady)
        {
            return;
        }

        if (_windowsChangedDebounce is null)
        {
            _windowsChangedDebounce = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(120),
            };
            _windowsChangedDebounce.Tick += (_, _) =>
            {
                _windowsChangedDebounce.Stop();
                if (IsVisible && _webReady)
                {
                    _bridge.PushState();
                }
            };
        }

        _windowsChangedDebounce.Stop();
        _windowsChangedDebounce.Start();
    }

    public void SetLivePreviewEnabled(bool enabled)
    {
        _livePreviewRequested = enabled;
        if (enabled && CanRunLivePreview())
        {
            StartLivePreviewTimer();
            _ = CaptureAndPushLivePreviewAsync();
        }
        else
        {
            StopLivePreviewTimer();
        }
    }

    public void SetLivePreviewPausedForDrag(bool paused)
    {
        _livePreviewPausedForDrag = paused;
        if (paused)
        {
            StopLivePreviewTimer();
            return;
        }

        if (CanRunLivePreview())
        {
            StartLivePreviewTimer();
            _ = CaptureAndPushLivePreviewAsync();
        }
    }

    private bool CanRunLivePreview() =>
        _livePreviewRequested
        && IsVisible
        && _webReady
        && _isWindowActive
        && !_livePreviewPausedForDrag;

    private void StartLivePreviewTimer()
    {
        if (_livePreviewTimer is null)
        {
            _livePreviewTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(100),
            };
            _livePreviewTimer.Tick += OnLivePreviewTick;
        }

        if (!_livePreviewTimer.IsEnabled)
        {
            _livePreviewTimer.Start();
        }
    }

    private void StopLivePreviewTimer()
    {
        if (_livePreviewTimer is null)
        {
            return;
        }

        _livePreviewTimer.Stop();
    }

    private void OnLivePreviewTick(object? sender, EventArgs e)
    {
        if (!CanRunLivePreview())
        {
            StopLivePreviewTimer();
            return;
        }

        _ = CaptureAndPushLivePreviewAsync();
    }

    private async Task CaptureAndPushLivePreviewAsync()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        IReadOnlyList<MonitorLivePreviewFrame> frames;
        try
        {
            frames = await Task.Run(() => _services.LivePreview.CaptureAll(hwnd)).ConfigureAwait(true);
        }
        catch
        {
            return;
        }

        if (CanRunLivePreview())
        {
            _bridge.PushMonitorPreviews(frames);
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        WindowSnapper.SetLatchMainWindowHwnd(hwnd);

        ClampInitialBoundsToWorkArea();
        _isMaximized = WindowState == WindowState.Maximized;
        ApplyWindowChrome(_effectiveIsDark);
        UpdateMaximizedMargin();

        if (hwnd != IntPtr.Zero)
        {
            if (ShowMainWindowMessage != 0)
            {
                // Allow a non-elevated second launch (e.g. Start Menu shortcut) to wake this window
                // even when Latch is running elevated in the system tray.
                NativeMethods.ChangeWindowMessageFilterEx(
                    hwnd,
                    ShowMainWindowMessage,
                    NativeMethods.MSGFLT_ALLOW,
                    IntPtr.Zero);
            }

            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WindowChromeHitTestHook);
            _hwndSource?.AddHook(DisplayTopologyHook);
        }

        ApplyLatchIcon();
    }

    private void ClampInitialBoundsToWorkArea()
    {
        if (WindowState != WindowState.Normal)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var hMon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var mi = new NativeMethods.MonitorInfoEx
        {
            cbSize = Marshal.SizeOf<NativeMethods.MonitorInfoEx>(),
        };

        if (hMon == IntPtr.Zero || !NativeMethods.GetMonitorInfo(hMon, ref mi))
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        var workLeftDip = mi.rcWork.Left / scaleX;
        var workTopDip = mi.rcWork.Top / scaleY;
        var workWidthDip = mi.rcWork.Width / scaleX;
        var workHeightDip = mi.rcWork.Height / scaleY;

        var maxW = Math.Max(MinWidth, workWidthDip - 24.0);
        var maxH = Math.Max(MinHeight, workHeightDip - 24.0);

        if (Width > maxW || Height > maxH)
        {
            Width = Math.Min(Width, maxW);
            Height = Math.Min(Height, maxH);
            Left = workLeftDip + Math.Max(0, (workWidthDip - Width) / 2.0);
            Top = workTopDip + Math.Max(0, (workHeightDip - Height) / 2.0);
        }
    }

    internal void RestoreAndActivateFromTray()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        if (CanRunLivePreview())
        {
            StartLivePreviewTimer();
            _ = CaptureAndPushLivePreviewAsync();
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.SetForegroundWindow(hwnd);
        }
    }

    private IntPtr WindowChromeHitTestHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (ShowMainWindowMessage != 0 && (uint)msg == ShowMainWindowMessage)
        {
            handled = true;
            Dispatcher.BeginInvoke(RestoreAndActivateFromTray);
            return IntPtr.Zero;
        }

        if (msg != NativeMethods.WM_NCHITTEST || !NativeMethods.GetWindowRect(hwnd, out var winRect))
        {
            return IntPtr.Zero;
        }

        var raw = lParam.ToInt64();
        var screenX = (short)(raw & 0xFFFF);
        var screenY = (short)((raw >> 16) & 0xFFFF);

        if (screenX < winRect.Left || screenX >= winRect.Right
            || screenY < winRect.Top || screenY >= winRect.Bottom)
        {
            return IntPtr.Zero;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        if (WindowState == WindowState.Normal)
        {
            var resizeX = (int)Math.Ceiling(ResizeBorderDip * scaleX);
            var resizeY = (int)Math.Ceiling(ResizeBorderDip * scaleY);

            var onLeft = screenX < winRect.Left + resizeX;
            var onRight = screenX >= winRect.Right - resizeX;
            var onTop = screenY < winRect.Top + resizeY;
            var onBottom = screenY >= winRect.Bottom - resizeY;

            if (onTop && onLeft)
            {
                handled = true;
                return (IntPtr)NativeMethods.HTTOPLEFT;
            }

            if (onTop && onRight)
            {
                handled = true;
                return (IntPtr)NativeMethods.HTTOPRIGHT;
            }

            if (onBottom && onLeft)
            {
                handled = true;
                return (IntPtr)NativeMethods.HTBOTTOMLEFT;
            }

            if (onBottom && onRight)
            {
                handled = true;
                return (IntPtr)NativeMethods.HTBOTTOMRIGHT;
            }

            if (onLeft)
            {
                handled = true;
                return (IntPtr)NativeMethods.HTLEFT;
            }

            if (onRight)
            {
                handled = true;
                return (IntPtr)NativeMethods.HTRIGHT;
            }

            if (onTop)
            {
                handled = true;
                return (IntPtr)NativeMethods.HTTOP;
            }

            if (onBottom)
            {
                handled = true;
                return (IntPtr)NativeMethods.HTBOTTOM;
            }
        }

        var headerTopPx = winRect.Top + (int)Math.Round(RootGrid.Margin.Top * scaleY);
        var headerBottomPx = headerTopPx + (int)Math.Round(TitlebarHeightDip * scaleY);
        if (screenY >= headerTopPx && screenY < headerBottomPx)
        {
            handled = true;
            return (IntPtr)NativeMethods.HTCAPTION;
        }

        return IntPtr.Zero;
    }

    private void OnSystemThemeChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_webThemeMode == "system")
            {
                ApplyWindowChrome(_services.Theme.IsDarkTheme);
            }

            ApplyLatchIcon();

            if (_webReady)
            {
                _bridge.PushState();
            }
        });
    }

    private void ApplyLatchIcon()
    {
        var palette = LatchBrandIcon.PaletteFor(_services.Theme);
        try
        {
            Icon = LatchBrandIcon.CreateBitmapSource(palette, 256);
        }
        catch
        {
            var fallback = AppIcon.TryLoadWindowIcon();
            if (fallback is not null)
            {
                Icon = fallback;
            }
        }

        // Start Menu / Desktop shortcuts still resolve Latch.exe's embedded stock
        // ApplicationIcon — retarget them at an accent-colored AppData brand.ico.
        LatchShellBrandIcon.Apply(_services.Theme);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        DrawingIcon? big = null;
        DrawingIcon? small = null;
        try
        {
            (big, small) = LatchBrandIcon.CreateShellIcons(palette);

            // WM_SETICON owns a reference while our Icon instances stay alive.
            NativeMethods.SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_BIG, big.Handle);
            NativeMethods.SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_SMALL, small.Handle);
            NativeMethods.SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_SMALL2, small.Handle);

            // Also replace the window-class icons so the taskbar does not keep the
            // stock blue ApplicationIcon from Latch.exe when Explorer refreshes.
            NativeMethods.SetClassLongPtr(hwnd, NativeMethods.GCLP_HICON, big.Handle);
            NativeMethods.SetClassLongPtr(hwnd, NativeMethods.GCLP_HICONSM, small.Handle);

            var previousBig = _nativeBigIcon;
            var previousSmall = _nativeSmallIcon;
            _nativeBigIcon = big;
            _nativeSmallIcon = small;
            big = null;
            small = null;
            previousBig?.Dispose();
            previousSmall?.Dispose();
        }
        catch
        {
            big?.Dispose();
            small?.Dispose();
        }
    }

    private void ReleaseNativeIcons()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_BIG, IntPtr.Zero);
            NativeMethods.SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_SMALL, IntPtr.Zero);
            NativeMethods.SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_SMALL2, IntPtr.Zero);
        }

        _nativeBigIcon?.Dispose();
        _nativeSmallIcon?.Dispose();
        _nativeBigIcon = null;
        _nativeSmallIcon = null;
    }

    private void OnWebThemeSynced(string mode, bool isDark)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _webThemeMode = mode;
            ApplyWindowChrome(isDark);
        });
    }

    private void ApplyWindowChrome(bool isDark)
    {
        _effectiveIsDark = isDark;
        _micaEnabled = IsTransparencyEffectsEnabled();

        // Keep the window chrome transparent for Mica, but paint WebView2 with an
        // opaque backdrop. A transparent WebView default flashes white while menus
        // and tooltips open, and box-shadows composite as a pale halo.
        var webViewBackdrop = isDark ? DarkBackdropDrawing : LightBackdropDrawing;
        DashboardWebView.DefaultBackgroundColor = webViewBackdrop;

        if (_micaEnabled)
        {
            Background = System.Windows.Media.Brushes.Transparent;
            RootGrid.Background = System.Windows.Media.Brushes.Transparent;
        }
        else
        {
            var bgBrush = new SolidColorBrush(isDark ? DarkBackdropMedia : LightBackdropMedia);
            bgBrush.Freeze();
            Background = bgBrush;
            RootGrid.Background = bgBrush;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            WindowsThemeService.ApplyImmersiveDarkMode(hwnd, isDark);

            var cornerPreference = NativeMethods.DWMWCP_ROUND;
            NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
                ref cornerPreference,
                sizeof(int));

            var backdrop = _micaEnabled
                ? NativeMethods.DWMSBT_MAINWINDOW
                : NativeMethods.DWMSBT_NONE;
            NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE,
                ref backdrop,
                sizeof(int));
        }
    }

    private static bool IsTransparencyEffectsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("EnableTransparency") is int enabled)
            {
                return enabled != 0;
            }
        }
        catch
        {
            // Fall through to enabled default.
        }

        return true;
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            _services.HandleDisplayResume("power resume");
            if (_webReady)
            {
                _bridge.PushState();
            }
        });
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is not (SessionSwitchReason.SessionUnlock or SessionSwitchReason.SessionLogon))
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            _services.HandleDisplayResume(e.Reason.ToString());
            if (_webReady)
            {
                _bridge.PushState();
            }
        });
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color
            or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Window))
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            ApplyWindowChrome(_effectiveIsDark);
            if (_webReady)
            {
                _bridge.PushState();
            }
        });
    }

    private void OnWindowControlRequested(WindowControlAction action)
    {
        Dispatcher.BeginInvoke(() =>
        {
            switch (action)
            {
                case WindowControlAction.Minimize:
                    WindowState = WindowState.Minimized;
                    break;
                case WindowControlAction.ToggleMaximize:
                    WindowState = WindowState == WindowState.Maximized
                        ? WindowState.Normal
                        : WindowState.Maximized;
                    break;
                case WindowControlAction.Close:
                    Close();
                    break;
                case WindowControlAction.StartDrag:
                    SendNonClientMouseDown(NativeMethods.HTCAPTION);
                    break;
                case WindowControlAction.ResizeLeft:
                    SendNonClientMouseDown(NativeMethods.HTLEFT);
                    break;
                case WindowControlAction.ResizeRight:
                    SendNonClientMouseDown(NativeMethods.HTRIGHT);
                    break;
                case WindowControlAction.ResizeTop:
                    SendNonClientMouseDown(NativeMethods.HTTOP);
                    break;
                case WindowControlAction.ResizeBottom:
                    SendNonClientMouseDown(NativeMethods.HTBOTTOM);
                    break;
                case WindowControlAction.ResizeTopLeft:
                    SendNonClientMouseDown(NativeMethods.HTTOPLEFT);
                    break;
                case WindowControlAction.ResizeTopRight:
                    SendNonClientMouseDown(NativeMethods.HTTOPRIGHT);
                    break;
                case WindowControlAction.ResizeBottomLeft:
                    SendNonClientMouseDown(NativeMethods.HTBOTTOMLEFT);
                    break;
                case WindowControlAction.ResizeBottomRight:
                    SendNonClientMouseDown(NativeMethods.HTBOTTOMRIGHT);
                    break;
            }
        });
    }

    private void SendNonClientMouseDown(int hitTest)
    {
        if (WindowState == WindowState.Maximized && hitTest != NativeMethods.HTCAPTION)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.ReleaseCapture();
            NativeMethods.SendMessage(
                hwnd,
                NativeMethods.WM_NCLBUTTONDOWN,
                (IntPtr)hitTest,
                IntPtr.Zero);
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        _isMaximized = WindowState == WindowState.Maximized;
        UpdateMaximizedMargin();

        if (_webReady)
        {
            _bridge.PushState();
        }
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            UpdateMaximizedMargin();
        }
    }

    private IntPtr DisplayTopologyHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_DISPLAYCHANGE)
        {
            ScheduleDisplayTopologyRefresh("WM_DISPLAYCHANGE");
        }
        else if (msg == NativeMethods.WM_DPICHANGED)
        {
            ScheduleDisplayTopologyRefresh("WM_DPICHANGED");
        }
        else if (msg == NativeMethods.WM_SETTINGCHANGE
                 && wParam.ToInt32() == NativeMethods.SPI_SETWORKAREA)
        {
            ScheduleDisplayTopologyRefresh("SPI_SETWORKAREA");
        }

        return IntPtr.Zero;
    }

    private void ScheduleDisplayTopologyRefresh(string reason)
    {
        _pendingDisplayChangeReason = reason;
        _displayChangeDebounce ??= new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(300),
        };
        _displayChangeDebounce.Tick -= OnDisplayChangeDebounceTick;
        _displayChangeDebounce.Tick += OnDisplayChangeDebounceTick;
        _displayChangeDebounce.Stop();
        _displayChangeDebounce.Start();
    }

    private void OnDisplayChangeDebounceTick(object? sender, EventArgs e)
    {
        _displayChangeDebounce?.Stop();
        _services.HandleDisplayTopologyChanged(_pendingDisplayChangeReason);
        UpdateMaximizedMargin();
        if (_webReady)
        {
            _bridge.PushState();
        }
    }

    private void OnWindowDpiChanged(object sender, WpfDpiChangedEventArgs e)
    {
        UpdateMaximizedMargin();
        ScheduleDisplayTopologyRefresh("DpiChanged");
    }

    private void UpdateMaximizedMargin()
    {
        if (WindowState != WindowState.Maximized)
        {
            RootGrid.Margin = new Thickness(0);
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(hwnd, out var winRect))
        {
            var hMon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            var mi = new NativeMethods.MonitorInfoEx
            {
                cbSize = Marshal.SizeOf<NativeMethods.MonitorInfoEx>(),
            };

            if (hMon != IntPtr.Zero && NativeMethods.GetMonitorInfo(hMon, ref mi))
            {
                var left = Math.Max(0, mi.rcWork.Left - winRect.Left) / scaleX;
                var top = Math.Max(0, mi.rcWork.Top - winRect.Top) / scaleY;
                var right = Math.Max(0, winRect.Right - mi.rcWork.Right) / scaleX;
                var bottom = Math.Max(0, winRect.Bottom - mi.rcWork.Bottom) / scaleY;

                if (left > 0 || top > 0 || right > 0 || bottom > 0)
                {
                    RootGrid.Margin = new Thickness(left, top, right, bottom);
                    return;
                }
            }
        }

        var padPx = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXPADDEDBORDER);
        var fallbackX = SystemParameters.WindowResizeBorderThickness.Left + (padPx / scaleX);
        var fallbackY = SystemParameters.WindowResizeBorderThickness.Top + (padPx / scaleY);
        RootGrid.Margin = new Thickness(fallbackX, fallbackY, fallbackX, fallbackY);
    }

    private void OnPreviewWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_webEnvironment is null
            || !Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri)
            || !uri.AbsolutePath.StartsWith("/preview/", StringComparison.OrdinalIgnoreCase)
            || !uri.AbsolutePath.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var encoded = uri.AbsolutePath["/preview/".Length..^4];
        var monitorKey = Uri.UnescapeDataString(encoded);
        if (!_services.LivePreview.TryGetJpeg(monitorKey, out var bytes) || bytes.Length == 0)
        {
            e.Response = _webEnvironment.CreateWebResourceResponse(
                null,
                404,
                "Not Found",
                "Content-Type: text/plain");
            return;
        }

        if (_previewStreams.Remove(monitorKey, out var previous))
        {
            previous.Dispose();
        }

        var stream = new MemoryStream(bytes, writable: false);
        _previewStreams[monitorKey] = stream;
        e.Response = _webEnvironment.CreateWebResourceResponse(
            stream,
            200,
            "OK",
            "Content-Type: image/jpeg\nCache-Control: no-store");
    }

    private static bool IsAllowedWebUiUri(string? rawUri) =>
        Uri.TryCreate(rawUri, UriKind.Absolute, out var uri)
        && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        && string.Equals(uri.Host, VirtualHost, StringComparison.OrdinalIgnoreCase);

    private async void OnLoadedAsync(object sender, RoutedEventArgs e)
    {
        if (_webReady)
        {
            return;
        }

        try
        {
            DashboardWebView.AllowExternalDrop = false;

            var userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Latch",
                "WebView2");
            Directory.CreateDirectory(userDataFolder);

            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder);
            _webEnvironment = env;
            await DashboardWebView.EnsureCoreWebView2Async(env);

            var core = DashboardWebView.CoreWebView2;
            core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Auto;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsNonClientRegionSupportEnabled = true;
#if !DEBUG
            core.Settings.AreDevToolsEnabled = false;
#endif

            var webUiDir = Path.Combine(AppContext.BaseDirectory, "WebUi");
            core.SetVirtualHostNameToFolderMapping(
                VirtualHost,
                webUiDir,
                CoreWebView2HostResourceAccessKind.Allow);
            core.AddWebResourceRequestedFilter(
                $"https://{VirtualHost}/preview/*",
                CoreWebView2WebResourceContext.Image);
            core.WebResourceRequested += OnPreviewWebResourceRequested;

            // Strictly confine the elevated WebView2 host to https://appassets.latch.local
            core.NavigationStarting += (_, args) =>
            {
                if (!IsAllowedWebUiUri(args.Uri))
                {
                    args.Cancel = true;
                }
            };
            core.FrameNavigationStarting += (_, args) =>
            {
                if (!IsAllowedWebUiUri(args.Uri))
                {
                    args.Cancel = true;
                }
            };
            core.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
            };

            core.WebMessageReceived += (_, args) =>
            {
                if (!IsAllowedWebUiUri(args.Source))
                {
                    return;
                }

                var msg = args.TryGetWebMessageAsString();
                if (!string.IsNullOrWhiteSpace(msg))
                {
                    _bridge.HandleMessage(msg);
                }
            };

            core.NavigationCompleted += (_, _) =>
            {
                _webReady = true;
                _bridge.PushState();
            };

            var sysDarkParam = _services.Theme.IsDarkTheme ? "1" : "0";
            var accentParam = _services.Theme.AccentHex.TrimStart('#');
            core.Navigate($"https://{VirtualHost}/index.html?sysDark={sysDarkParam}&accent={accentParam}");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Latch could not initialize Microsoft Edge WebView2 Runtime:\n{ex.Message}",
                "Latch",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void PostJsonToWeb(string json)
    {
        if (!_webReady || DashboardWebView.CoreWebView2 is null)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => PostJsonToWeb(json));
            return;
        }

        try
        {
            DashboardWebView.CoreWebView2.PostWebMessageAsJson(json);
        }
        catch
        {
            // Ignore transient disposal / navigation races.
        }
    }

    private void OnWindowActivated(object? sender, EventArgs e)
    {
        _isWindowActive = true;
        if (CanRunLivePreview())
        {
            StartLivePreviewTimer();
            _ = CaptureAndPushLivePreviewAsync();
        }

        ApplyWindowChrome(_effectiveIsDark);
        if (_webReady)
        {
            _bridge.PushState();
        }
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        _isWindowActive = false;
        StopLivePreviewTimer();
        if (_webReady)
        {
            _bridge.ClearMonitorPreviews();
        }

        _services.Hotkeys?.CancelCapture();
        if (_webReady)
        {
            _bridge.PushState();
        }
    }

    public async Task RunStartupUpdateCheckAsync()
    {
        for (var i = 0; i < 120 && !_webReady; i++)
        {
            await Task.Delay(250).ConfigureAwait(true);
        }

        if (!_webReady)
        {
            return;
        }

        await Task.Run(() => _services.Updates.SyncLocalPendingRestart()).ConfigureAwait(true);
        _bridge.PushState();

        if (!_services.Updates.CheckOnStartup)
        {
            return;
        }

        var message = await Task.Run(() => _services.Updates.CheckForUpdatesAsync()).ConfigureAwait(true);
        _bridge.PushState();
        if (message.StartsWith("Update available", StringComparison.OrdinalIgnoreCase)
            && _services.Updates.PendingVersion is { Length: > 0 } pendingVer)
        {
            _bridge.PushUpdateEvent("updateAvailable", pendingVer);
        }
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
        {
            _webReady = false;
            try
            {
                DashboardWebView.Dispose();
            }
            catch
            {
                // Best-effort release of WebView2 file handles during shutdown/update.
            }

            return;
        }

        e.Cancel = true;
        StopLivePreviewTimer();
        if (_webReady)
        {
            _bridge.ClearMonitorPreviews();
        }

        Hide();

        // Suspend WebView2 while hidden in the system tray to minimize background RAM.
        if (_webReady && DashboardWebView.CoreWebView2 is { } core)
        {
            try
            {
                await core.TrySuspendAsync();
            }
            catch
            {
                // Ignore if media/navigation prevents suspend.
            }
        }
    }
}
