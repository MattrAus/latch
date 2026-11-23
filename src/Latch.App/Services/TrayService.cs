using System.Diagnostics;
using System.Windows.Forms;
using Latch.App.Native;

namespace Latch.App.Services;

public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly LayoutController _layouts;
    private readonly WindowSnapper _snapper;
    private readonly BorderlessForceService _borderless;
    private readonly ConfigService _config;
    private readonly WinEventHub _winEvents;
    private readonly WindowsThemeService _theme;
    private readonly LatchUpdateService _updates;
    private readonly MonitorService _monitors;
    private bool _disposed;

    public TrayService(
        LayoutController layouts,
        WindowSnapper snapper,
        BorderlessForceService borderless,
        ConfigService config,
        WinEventHub winEvents,
        WindowsThemeService theme,
        LatchUpdateService updates,
        MonitorService monitors)
    {
        _layouts = layouts;
        _snapper = snapper;
        _borderless = borderless;
        _config = config;
        _winEvents = winEvents;
        _theme = theme;
        _updates = updates;
        _monitors = monitors;

        _icon = new NotifyIcon
        {
            Text = "Latch — Hold Shift while dragging to snap",
            Visible = true,
            Icon = AppIcon.TryLoadNotifyIcon() ?? System.Drawing.SystemIcons.Application,
            ContextMenuStrip = BuildMenu(),
        };

        ApplyBrandIcon();
        _theme.Changed += OnThemeChanged;
        _icon.DoubleClick += (_, _) => ShowMain();
    }

    private void OnThemeChanged()
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(ApplyBrandIcon);
            return;
        }

        ApplyBrandIcon();
    }

    private void ApplyBrandIcon()
    {
        if (_disposed)
        {
            return;
        }

        Icon? next = null;
        try
        {
            // NotifyIcon looks best with a multi-size icon; palette matches the in-app mark.
            next = LatchBrandIcon.CreateIcon(LatchBrandIcon.PaletteFor(_theme));
        }
        catch
        {
            next = AppIcon.TryLoadNotifyIcon();
        }

        if (next is null)
        {
            return;
        }

        var previous = _icon.Icon;
        _icon.Icon = next;
        if (previous is not null && !ReferenceEquals(previous, System.Drawing.SystemIcons.Application))
        {
            previous.Dispose();
        }
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Latch", null, (_, _) => ShowMain());
        menu.Items.Add("Edit zones on this monitor…", null, (_, _) => _layouts.OpenRegionEditor());
        menu.Items.Add("Flash active zones", null, (_, _) => _layouts.HighlightActive());
        menu.Items.Add("Next layout preset", null, (_, _) => _layouts.CycleAndFlash());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Latch last window", null, (_, _) => _snapper.TrySnapForegroundToCursorRegion(_winEvents.LastExternalForeground));
        menu.Items.Add("Pin borderless while open (Alt+Win+P)", null, (_, _) => _borderless.TogglePinForeground(_winEvents.LastExternalForeground));
        menu.Items.Add("Force borderless (15s)", null, (_, _) => _borderless.TryForceForeground(fallbackExternalHwnd: _winEvents.LastExternalForeground));
        menu.Items.Add("Stop forcing / Unlatch (Alt+Win+U)", null, (_, _) =>
        {
            if (_snapper.TryUnlatchActiveOrPinned(_borderless, _winEvents.LastExternalForeground, out var msg))
            {
                var main = System.Windows.Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();
                main?.SetStatus(msg);
            }
            else if (_borderless.IsPinned)
            {
                _borderless.UnpinAndRestoreAll("Stopped forcing the window size.");
            }
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Report a Bug…", null, (_, _) => OpenBugReport());
        menu.Items.Add("Sponsor Latch…", null, (_, _) => OpenSponsor());

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit Latch", null, (_, _) =>
        {
            var main = System.Windows.Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();
            main?.PrepareForExit();
            System.Windows.Application.Current.Shutdown();
        });
        return menu;
    }

    private void OpenBugReport()
    {
        var url = LatchSupportLinks.BuildBugReportUrl(_updates, _monitors);
        OpenUrl(url);
    }

    private void OpenSponsor()
    {
        var url = LatchSupportLinks.ResolveSponsorUrl(_config.General);
        OpenUrl(url);
    }

    private static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || uri.AbsoluteUri.Contains('"'))
        {
            return;
        }

        var explorerPath = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "explorer.exe");
        Process.Start(new ProcessStartInfo
        {
            FileName = System.IO.File.Exists(explorerPath) ? explorerPath : "explorer.exe",
            Arguments = $"\"{uri.AbsoluteUri}\"",
            UseShellExecute = false,
        });
    }

    private static void ShowMain()
    {
        var main = System.Windows.Application.Current.Windows.OfType<MainWindow>().FirstOrDefault()
                   ?? System.Windows.Application.Current.MainWindow;
        if (main is null)
        {
            return;
        }

        main.Show();
        main.WindowState = System.Windows.WindowState.Normal;
        main.Activate();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _theme.Changed -= OnThemeChanged;
        _icon.Visible = false;
        _icon.Dispose();
    }
}
