using System.Globalization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Latch.App.Native;
using Microsoft.Win32;
using MediaColor = System.Windows.Media.Color;
using WpfApplication = System.Windows.Application;

namespace Latch.App.Services;

/// <summary>
/// Tracks live Windows 10/11 Personalization settings (Light/Dark app theme and System Accent Color)
/// and broadcasts changes in real time when the user updates Windows Settings.
/// </summary>
public sealed class WindowsThemeService : IDisposable
{
    private const string PersonalizeRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string DwmRegistryPath = @"Software\Microsoft\Windows\DWM";
    private const string ExplorerAccentRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";

    private static readonly MediaColor DefaultWindowsAccent = MediaColor.FromRgb(0, 120, 212);

    private HwndSource? _hwndSource;
    private bool _disposed;

    public WindowsThemeService()
    {
        RefreshCore(raiseEvent: false);
        ApplyApplicationResources();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public event Action? Changed;

    public bool IsDarkTheme { get; private set; } = true;

    public MediaColor AccentColor { get; private set; } = DefaultWindowsAccent;

    /// <summary>Bright, luminous shade of the Windows accent for strokes, rings, and dividers on dark overlays.</summary>
    public MediaColor AccentLightColor { get; private set; } = MediaColor.FromRgb(76, 194, 255);

    /// <summary>Vivid mid-bright shade for active glide rings and highlights.</summary>
    public MediaColor AccentVividColor { get; private set; } = MediaColor.FromRgb(43, 166, 246);

    /// <summary>Deep jewel-tone shade of the Windows accent for translucent zone card and badge fills.</summary>
    public MediaColor AccentDarkColor { get; private set; } = MediaColor.FromRgb(0, 84, 148);

    /// <summary>Contrast-adjusted primary button fill color for native WPF controls.</summary>
    public MediaColor AccentButtonColor { get; private set; } = DefaultWindowsAccent;

    /// <summary>Legible foreground (#FFFFFF or #0A0A0C) over <see cref="AccentButtonColor"/>.</summary>
    public MediaColor AccentForegroundColor { get; private set; } = Colors.White;

    public string AccentHex { get; private set; } = "#0078D4";

    public static MediaColor WithAlpha(MediaColor color, byte alpha) =>
        MediaColor.FromArgb(alpha, color.R, color.G, color.B);

    public static void ApplyImmersiveDarkMode(IntPtr hwnd, bool isDark)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var useDark = isDark ? 1 : 0;
        var hr = NativeMethods.DwmSetWindowAttribute(
            hwnd,
            NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE,
            ref useDark,
            sizeof(int));

        if (hr != 0)
        {
            NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1,
                ref useDark,
                sizeof(int));
        }
    }

    public void AttachWindow(Window window)
    {
        if (new WindowInteropHelper(window).Handle is var existingHwnd && existingHwnd != IntPtr.Zero)
        {
            HookHwnd(existingHwnd);
            return;
        }

        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            HookHwnd(hwnd);
        };
    }

    public bool Refresh() => RefreshCore(raiseEvent: true);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
    }

    private void HookHwnd(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || _disposed)
        {
            return;
        }

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
        }

        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg is NativeMethods.WM_SETTINGCHANGE
            or NativeMethods.WM_DWMCOLORIZATIONCOLORCHANGED
            or NativeMethods.WM_THEMECHANGED
            or NativeMethods.WM_SYSCOLORCHANGE)
        {
            RefreshCore(raiseEvent: true);
        }

        return IntPtr.Zero;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        var app = WpfApplication.Current;
        if (app?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => RefreshCore(raiseEvent: true));
            return;
        }

        RefreshCore(raiseEvent: true);
    }

    private bool RefreshCore(bool raiseEvent)
    {
        var nextIsDark = ReadWindowsIsDarkTheme();
        var nextAccent = ReadWindowsAccentColor();

        if (nextIsDark == IsDarkTheme
            && nextAccent == AccentColor
            && !string.IsNullOrEmpty(AccentHex)
            && raiseEvent)
        {
            return false;
        }

        IsDarkTheme = nextIsDark;
        AccentColor = nextAccent;
        AccentHex = string.Create(
            CultureInfo.InvariantCulture,
            $"#{nextAccent.R:X2}{nextAccent.G:X2}{nextAccent.B:X2}");

        DeriveShades(nextAccent, nextIsDark);
        ApplyApplicationResources();

        if (raiseEvent)
        {
            Changed?.Invoke();
        }

        return true;
    }

    private void DeriveShades(MediaColor accent, bool isDark)
    {
        RgbToHsl(accent, out var h, out var s, out var l);

        var boostedSat = s < 0.06 ? s : Math.Clamp(Math.Max(s, 0.42), 0.0, 1.0);
        AccentLightColor = HslToRgb(h, boostedSat, Math.Clamp(Math.Max(l + 0.18, 0.68), 0.64, 0.80));
        AccentVividColor = HslToRgb(h, boostedSat, Math.Clamp(Math.Max(l + 0.08, 0.56), 0.52, 0.72));
        AccentDarkColor = HslToRgb(h, Math.Clamp(s, 0.0, 0.90), Math.Clamp(Math.Min(l, 0.30), 0.22, 0.34));

        var buttonLightness = isDark
            ? Math.Clamp(Math.Max(l + 0.10, 0.56), 0.52, 0.74)
            : Math.Clamp(Math.Min(l, 0.46), 0.36, 0.48);
        AccentButtonColor = HslToRgb(h, s, buttonLightness);

        var buttonLuminance = RelativeLuminance(AccentButtonColor);
        AccentForegroundColor = buttonLuminance > 0.34
            ? MediaColor.FromRgb(10, 10, 12)
            : Colors.White;
    }

    private void ApplyApplicationResources()
    {
        var app = WpfApplication.Current;
        if (app?.Resources is not { } resources)
        {
            return;
        }

        var accentBrush = new SolidColorBrush(AccentButtonColor);
        accentBrush.Freeze();
        var accentBrightBrush = new SolidColorBrush(AccentLightColor);
        accentBrightBrush.Freeze();
        var accentSoftBrush = new SolidColorBrush(WithAlpha(AccentDarkColor, 180));
        accentSoftBrush.Freeze();
        var accentFgBrush = new SolidColorBrush(AccentForegroundColor);
        accentFgBrush.Freeze();

        resources["AccentBrush"] = accentBrush;
        resources["AccentBrightBrush"] = accentBrightBrush;
        resources["AccentSoftBrush"] = accentSoftBrush;
        resources["AccentForegroundBrush"] = accentFgBrush;
    }

    private static bool ReadWindowsIsDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeRegistryPath);
            if (key?.GetValue("AppsUseLightTheme") is int appsUseLight)
            {
                return appsUseLight == 0;
            }
        }
        catch
        {
            // Fall through to system color fallback.
        }

        if (SystemParameters.HighContrast)
        {
            return RelativeLuminance(System.Windows.SystemColors.WindowColor) < 0.5;
        }

        return true;
    }

    private static MediaColor ReadWindowsAccentColor()
    {
        // 1. Primary source: HKCU\Software\Microsoft\Windows\DWM -> AccentColor (ABGR DWORD: 0xAABBGGRR)
        if (TryReadAbgrRegistryColor(DwmRegistryPath, "AccentColor", out var dwmAccent))
        {
            return dwmAccent;
        }

        // 2. Explorer Accent menu / palette fallback
        if (TryReadAbgrRegistryColor(ExplorerAccentRegistryPath, "AccentColorMenu", out var menuAccent))
        {
            return menuAccent;
        }

        if (TryReadAccentPaletteColor(out var paletteAccent))
        {
            return paletteAccent;
        }

        // 3. WPF SystemParameters.WindowGlassColor fallback
        try
        {
            var glass = SystemParameters.WindowGlassColor;
            if (glass.R != 0 || glass.G != 0 || glass.B != 0)
            {
                return MediaColor.FromRgb(glass.R, glass.G, glass.B);
            }
        }
        catch
        {
            // Ignore if DWM glass parameters are unavailable.
        }

        // 4. DwmGetColorizationColor (0xAARRGGBB) fallback
        try
        {
            if (NativeMethods.DwmGetColorizationColor(out var argb, out _) == 0 && (argb & 0x00FFFFFF) != 0)
            {
                var r = (byte)((argb >> 16) & 0xFF);
                var g = (byte)((argb >> 8) & 0xFF);
                var b = (byte)(argb & 0xFF);
                return MediaColor.FromRgb(r, g, b);
            }
        }
        catch
        {
            // Ignore DWM query failure.
        }

        return DefaultWindowsAccent;
    }

    private static bool TryReadAbgrRegistryColor(string subKeyPath, string valueName, out MediaColor color)
    {
        color = default;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(subKeyPath);
            var raw = key?.GetValue(valueName);
            uint abgr;
            switch (raw)
            {
                case int intVal:
                    abgr = unchecked((uint)intVal);
                    break;
                case long longVal:
                    abgr = unchecked((uint)longVal);
                    break;
                default:
                    return false;
            }

            if ((abgr & 0x00FFFFFF) == 0 && (abgr >> 24) == 0)
            {
                return false;
            }

            var r = (byte)(abgr & 0xFF);
            var g = (byte)((abgr >> 8) & 0xFF);
            var b = (byte)((abgr >> 16) & 0xFF);
            color = MediaColor.FromRgb(r, g, b);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryReadAccentPaletteColor(out MediaColor color)
    {
        color = default;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(ExplorerAccentRegistryPath);
            if (key?.GetValue("AccentPalette") is byte[] { Length: >= 16 } palette)
            {
                // Entry 3 (bytes 12..14) is the base Windows system accent in RGBA order.
                color = MediaColor.FromRgb(palette[12], palette[13], palette[14]);
                return true;
            }
        }
        catch
        {
            // Ignore malformed registry binary value.
        }

        return false;
    }

    private static double RelativeLuminance(MediaColor c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));
    }

    private static void RgbToHsl(MediaColor c, out double h, out double s, out double l)
    {
        var r = c.R / 255.0;
        var g = c.G / 255.0;
        var b = c.B / 255.0;

        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        l = (max + min) / 2.0;
        if (delta < 1e-6)
        {
            h = 0;
            s = 0;
            return;
        }

        s = delta / (1.0 - Math.Abs((2.0 * l) - 1.0));
        if (Math.Abs(max - r) < 1e-6)
        {
            h = 60.0 * (((g - b) / delta) % 6.0);
        }
        else if (Math.Abs(max - g) < 1e-6)
        {
            h = 60.0 * (((b - r) / delta) + 2.0);
        }
        else
        {
            h = 60.0 * (((r - g) / delta) + 4.0);
        }

        if (h < 0)
        {
            h += 360.0;
        }
    }

    private static MediaColor HslToRgb(double h, double s, double l)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        s = Math.Clamp(s, 0.0, 1.0);
        l = Math.Clamp(l, 0.0, 1.0);

        var c = (1.0 - Math.Abs((2.0 * l) - 1.0)) * s;
        var x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
        var m = l - (c / 2.0);

        var (r1, g1, b1) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };

        var r = (byte)Math.Clamp(Math.Round((r1 + m) * 255.0), 0, 255);
        var g = (byte)Math.Clamp(Math.Round((g1 + m) * 255.0), 0, 255);
        var b = (byte)Math.Clamp(Math.Round((b1 + m) * 255.0), 0, 255);
        return MediaColor.FromRgb(r, g, b);
    }
}
