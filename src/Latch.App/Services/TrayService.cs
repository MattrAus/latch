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
    private readonly WinEventHub _winEvents;
    private readonly WindowsThemeService _theme;
    private readonly MonitorService _monitors;
    private readonly ContextMenuStrip _menu;
    private bool _disposed;

    public TrayService(
        LayoutController layouts,
        WindowSnapper snapper,
        BorderlessForceService borderless,
        WinEventHub winEvents,
        WindowsThemeService theme,
        MonitorService monitors)
    {
        _layouts = layouts;
        _snapper = snapper;
        _borderless = borderless;
        _winEvents = winEvents;
        _theme = theme;
        _monitors = monitors;

        _menu = new ContextMenuStrip();
        _menu.Opening += OnMenuOpening;

        _icon = new NotifyIcon
        {
            Text = "Latch — drag windows into zones · double-click to open",
            Visible = true,
            Icon = AppIcon.TryLoadNotifyIcon() ?? System.Drawing.SystemIcons.Application,
            ContextMenuStrip = _menu,
        };

        RebuildMenu();
        ApplyBrandIcon();
        _theme.Changed += OnThemeChanged;
        _icon.DoubleClick += (_, _) => ShowMain();
    }

    private void OnMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e) =>
        RebuildMenu();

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

    private void RebuildMenu()
    {
        _menu.Items.Clear();

        _menu.Items.Add(Item("Open Latch", ShowMain));
        _menu.Items.Add(new ToolStripSeparator());

        var layouts = new ToolStripMenuItem("Layouts");
        layouts.DropDownItems.Add(Item("Next preset", () => _layouts.CycleAndFlash(direction: 1)));
        layouts.DropDownItems.Add(Item("Previous preset", () => _layouts.CycleAndFlash(direction: -1)));
        layouts.DropDownItems.Add(new ToolStripSeparator());
        layouts.DropDownItems.Add(Item("Edit zones…", () => _layouts.OpenRegionEditor()));
        layouts.DropDownItems.Add(Item("Flash zones", () => _layouts.HighlightActive()));
        layouts.DropDownItems.Add(Item("Aspect columns", () => _layouts.ApplyAspectAwareColumns()));
        layouts.DropDownItems.Add(Item("Tile windows into zones", () =>
        {
            var placed = _snapper.TryTileAllOnMonitor(null, _borderless);
            SetStatus(placed > 0
                ? $"Tiled {placed} window(s) into zones."
                : "No windows to tile on this monitor.");
        }));
        _menu.Items.Add(layouts);

        var window = new ToolStripMenuItem("Window");
        window.DropDownItems.Add(Item("Snap under cursor", () =>
            _snapper.TrySnapForegroundToCursorRegion(_winEvents.LastExternalForeground)));
        window.DropDownItems.Add(Item("Center in zone", () =>
        {
            if (_snapper.TryCenterFocused(_winEvents.LastExternalForeground))
            {
                SetStatus("Centered window.");
            }
        }));
        window.DropDownItems.Add(Item("Move to next monitor", () =>
        {
            if (_snapper.TryThrowToMonitor(1, _borderless, _winEvents.LastExternalForeground))
            {
                SetStatus("Moved window to next monitor.");
            }
        }));
        window.DropDownItems.Add(new ToolStripSeparator());

        if (_borderless.IsPinned)
        {
            window.DropDownItems.Add(Item("Unpin / unlatch", UnlatchOrUnpin));
        }
        else
        {
            window.DropDownItems.Add(Item("Pin borderless", () =>
                _borderless.TogglePinForeground(_winEvents.LastExternalForeground)));
            window.DropDownItems.Add(Item("Force borderless (pin while open)", () =>
                _borderless.TryForceForeground(fallbackExternalHwnd: _winEvents.LastExternalForeground)));
            window.DropDownItems.Add(Item("Unlatch window", UnlatchOrUnpin));
        }

        _menu.Items.Add(window);
        _menu.Items.Add(new ToolStripSeparator());

        var help = new ToolStripMenuItem("Help");
        help.DropDownItems.Add(Item("Report a bug…", OpenBugReport));
        help.DropDownItems.Add(Item("Sponsor Latch…", OpenSponsor));
        _menu.Items.Add(help);

        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(Item("Quit", () =>
        {
            var main = System.Windows.Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();
            main?.PrepareForExit();
            System.Windows.Application.Current.Shutdown();
        }));
    }

    private void UnlatchOrUnpin()
    {
        if (_snapper.TryUnlatchActiveOrPinned(_borderless, _winEvents.LastExternalForeground, out var msg))
        {
            SetStatus(msg);
        }
        else if (_borderless.IsPinned)
        {
            _borderless.UnpinAndRestoreAll("Stopped forcing the window size.");
        }
    }

    private static ToolStripMenuItem Item(string text, Action action) =>
        new(text, image: null, (_, _) => action());

    private static void SetStatus(string message)
    {
        var main = System.Windows.Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();
        main?.SetStatus(message);
    }

    private void OpenBugReport()
    {
        var url = LatchSupportLinks.BuildBugReportUrl(_monitors);
        OpenUrl(url);
    }

    private static void OpenSponsor()
    {
        OpenUrl(LatchSupportLinks.SponsorUrl);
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
                   ?? System.Windows.Application.Current.MainWindow as MainWindow;
        if (main is not null)
        {
            main.RestoreAndActivateFromTray();
            return;
        }

        var fallback = System.Windows.Application.Current.MainWindow;
        if (fallback is null)
        {
            return;
        }

        fallback.Show();
        fallback.WindowState = System.Windows.WindowState.Normal;
        fallback.Activate();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _theme.Changed -= OnThemeChanged;
        _menu.Opening -= OnMenuOpening;
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }
}
