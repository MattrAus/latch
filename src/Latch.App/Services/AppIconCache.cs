using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;
using Latch.App.Native;
using Microsoft.Win32;
using DrawingIcon = System.Drawing.Icon;
using ImagingInterop = System.Windows.Interop.Imaging;

namespace Latch.App.Services;

public sealed record AppVisualInfo(
    string ExeName,
    string? ExePath,
    string AppName,
    string? IconDataUrl);

public sealed record KnownAppEntry(
    string ExeName,
    string AppName,
    string? ExePath,
    string? IconDataUrl,
    bool IsRunning,
    string Source);

public sealed partial class AppIconCache
{
    private const int MaxDiscoveredCatalogSize = 72;
    private const int IconPixelSize = 48;

    private static readonly Dictionary<string, string> CuratedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["explorer.exe"] = "File Explorer",
        ["ApplicationFrameHost.exe"] = "Windows App",
        ["WindowsTerminal.exe"] = "Windows Terminal",
        ["wt.exe"] = "Windows Terminal",
        ["Code.exe"] = "Visual Studio Code",
        ["Code - Insiders.exe"] = "VS Code Insiders",
        ["Cursor.exe"] = "Cursor",
        ["devenv.exe"] = "Visual Studio",
        ["Discord.exe"] = "Discord",
        ["DiscordPTB.exe"] = "Discord PTB",
        ["DiscordCanary.exe"] = "Discord Canary",
        ["Spotify.exe"] = "Spotify",
        ["obs64.exe"] = "OBS Studio",
        ["steam.exe"] = "Steam",
        ["EpicGamesLauncher.exe"] = "Epic Games",
        ["Battle.net.exe"] = "Battle.net",
        ["msedge.exe"] = "Microsoft Edge",
        ["chrome.exe"] = "Google Chrome",
        ["firefox.exe"] = "Firefox",
        ["brave.exe"] = "Brave",
        ["vivaldi.exe"] = "Vivaldi",
        ["arc.exe"] = "Arc",
        ["slack.exe"] = "Slack",
        ["Teams.exe"] = "Microsoft Teams",
        ["ms-teams.exe"] = "Microsoft Teams",
        ["Notion.exe"] = "Notion",
        ["Obsidian.exe"] = "Obsidian",
        ["vlc.exe"] = "VLC Media Player",
        ["notepad.exe"] = "Notepad",
    };

    private static readonly HashSet<string> ExcludedUtilityExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd.exe",
        "powershell.exe",
        "pwsh.exe",
        "conhost.exe",
        "msiexec.exe",
        "rundll32.exe",
        "regedit.exe",
        "taskmgr.exe",
        "mmc.exe",
        "control.exe",
        "wsreset.exe",
        "charmap.exe",
        "cleanmgr.exe",
        "dfrgui.exe",
        "iscsicpl.exe",
        "odbcad32.exe",
        "perfmon.exe",
        "resmon.exe",
        "msinfo32.exe",
        "eventvwr.exe",
        "update.exe",
        "squirrel.exe",
        "crashreportclient.exe",
        "unitycrashhandler64.exe",
        "unitycrashhandler32.exe",
        "ueprereqsetup_x64.exe",
        "dxsetup.exe",
        "createdump.exe",
        "latch.app.exe",
        "latch.exe",
    };

    private static readonly string[] ExcludedShortcutKeywords =
    [
        "uninstall",
        "unins0",
        "remove ",
        "setup",
        "installer",
        "updater",
        "crash handler",
        "command prompt",
        "developer command",
        "powershell",
        "administrative",
        "documentation",
        "release notes",
        "readme",
        "manual",
        "help",
        "website",
        "diagnostic",
        "telemetry",
    ];

    private readonly ConcurrentDictionary<string, AppVisualInfo> _byFullPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _exeNameToPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _exeNameToFriendlyHint = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AppVisualInfo> _recentlySeenRunning = new(StringComparer.OrdinalIgnoreCase);
    private readonly WindowsThemeService? _theme;
    private readonly object _brandIconGate = new();
    private volatile IReadOnlyList<AppVisualInfo> _discoveredCatalog = [];
    private string? _brandIconDataUrl;
    private string? _brandIconKey;

    public AppIconCache(WindowsThemeService? theme = null)
    {
        _theme = theme;
    }

    public event Action? CatalogUpdated;

    public void StartBackgroundDiscovery()
    {
        var worker = new Thread(RunDiscoveryWorker)
        {
            Name = "Latch.AppDiscovery",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
        };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    public AppVisualInfo ResolveForWindow(string exeName, string? exePath)
    {
        var cleanExe = NormalizeExeName(exeName);
        if (string.IsNullOrEmpty(cleanExe))
        {
            return new AppVisualInfo("", null, "Window", null);
        }

        if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
        {
            var resolved = WithLiveBrandIcon(GetOrExtractByPath(exePath, null));
            _recentlySeenRunning[cleanExe] = resolved;
            return resolved;
        }

        if (_exeNameToPath.TryGetValue(cleanExe, out var knownPath) && File.Exists(knownPath))
        {
            var resolved = WithLiveBrandIcon(GetOrExtractByPath(knownPath, null));
            _recentlySeenRunning[cleanExe] = resolved;
            return resolved;
        }

        var fallback = WithLiveBrandIcon(
            new AppVisualInfo(cleanExe, null, ResolveFriendlyName(cleanExe, null, null), null));
        _recentlySeenRunning.TryAdd(cleanExe, fallback);
        return fallback;
    }

    public AppVisualInfo ResolveForRule(string exeName, string? ruleExePath)
    {
        var cleanExe = NormalizeExeName(exeName);
        if (string.IsNullOrEmpty(cleanExe))
        {
            return new AppVisualInfo("", null, "App", null);
        }

        if (!string.IsNullOrWhiteSpace(ruleExePath) && File.Exists(ruleExePath))
        {
            return WithLiveBrandIcon(GetOrExtractByPath(ruleExePath, null));
        }

        if (_exeNameToPath.TryGetValue(cleanExe, out var knownPath) && File.Exists(knownPath))
        {
            return WithLiveBrandIcon(GetOrExtractByPath(knownPath, null));
        }

        var appPathsResolved = TryLookupRegistryAppPath(cleanExe);
        if (appPathsResolved is not null && File.Exists(appPathsResolved))
        {
            _exeNameToPath[cleanExe] = appPathsResolved;
            return WithLiveBrandIcon(GetOrExtractByPath(appPathsResolved, null));
        }

        _exeNameToFriendlyHint.TryGetValue(cleanExe, out var hint);
        return WithLiveBrandIcon(
            new AppVisualInfo(cleanExe, ruleExePath, ResolveFriendlyName(cleanExe, null, hint), null));
    }

    public AppVisualInfo ResolveExecutableFile(string fullPath)
    {
        var resolved = WithLiveBrandIcon(GetOrExtractByPath(fullPath, null));
        if (!string.IsNullOrEmpty(resolved.ExeName))
        {
            _recentlySeenRunning[resolved.ExeName] = resolved;
        }

        return resolved;
    }

    /// <summary>
    /// Latch.exe ships a stock ApplicationIcon. Zone lists and badges should show the
    /// same live mark as the title bar, including the current Windows accent and theme.
    /// </summary>
    private AppVisualInfo WithLiveBrandIcon(AppVisualInfo info)
    {
        if (!IsLatchExecutable(info.ExeName) && !IsLatchExecutable(info.ExePath))
        {
            return info;
        }

        var brandIcon = CurrentBrandIconDataUrl();
        return brandIcon is null ? info : info with { IconDataUrl = brandIcon };
    }

    private string? CurrentBrandIconDataUrl()
    {
        if (_theme is null)
        {
            return null;
        }

        var palette = LatchBrandIcon.PaletteFor(_theme);
        var key = string.Create(
            CultureInfo.InvariantCulture,
            $"{palette.Tile.ToArgb():X8}:{palette.Border.ToArgb():X8}:{palette.Accent.ToArgb():X8}:{palette.UpperPane.ToArgb():X8}:{palette.LowerPane.ToArgb():X8}");

        lock (_brandIconGate)
        {
            if (_brandIconDataUrl is not null && string.Equals(_brandIconKey, key, StringComparison.Ordinal))
            {
                return _brandIconDataUrl;
            }

            _brandIconKey = key;
            _brandIconDataUrl = LatchBrandIcon.CreatePngDataUrl(palette, IconPixelSize);
            return _brandIconDataUrl;
        }
    }

    private static bool IsLatchExecutable(string? pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName))
        {
            return false;
        }

        var file = Path.GetFileName(pathOrName.Trim());
        return file.Equals("Latch.exe", StringComparison.OrdinalIgnoreCase)
               || file.Equals("Latch", StringComparison.OrdinalIgnoreCase);
    }

    public IReadOnlyList<KnownAppEntry> GetKnownApps(IReadOnlyList<OpenWindowInfo> openWindows)
    {
        var results = new List<KnownAppEntry>(64);
        var seenExes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Currently running apps first
        foreach (var win in openWindows)
        {
            var cleanExe = NormalizeExeName(win.ExeName);
            if (string.IsNullOrEmpty(cleanExe) || !seenExes.Add(cleanExe))
            {
                continue;
            }

            var info = ResolveForWindow(cleanExe, win.ExePath);
            results.Add(new KnownAppEntry(
                info.ExeName,
                info.AppName,
                info.ExePath,
                info.IconDataUrl,
                IsRunning: true,
                Source: "running"));
        }

        // 2. Recently seen running apps in this session (or manually browsed)
        foreach (var item in _recentlySeenRunning.Values.OrderBy(x => x.AppName, StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(item.ExeName) || !seenExes.Add(item.ExeName))
            {
                continue;
            }

            var recent = WithLiveBrandIcon(item);
            results.Add(new KnownAppEntry(
                recent.ExeName,
                recent.AppName,
                recent.ExePath,
                recent.IconDataUrl,
                IsRunning: false,
                Source: "recent"));
        }

        // 3. Pre-warmed discovered Start Menu / Steam / installed apps (zero I/O during PushState)
        foreach (var item in _discoveredCatalog)
        {
            if (string.IsNullOrEmpty(item.ExeName) || !seenExes.Add(item.ExeName))
            {
                continue;
            }

            results.Add(new KnownAppEntry(
                item.ExeName,
                item.AppName,
                item.ExePath,
                item.IconDataUrl,
                IsRunning: false,
                Source: "installed"));
        }

        return results;
    }

    public static string PrettifyExeStem(string exeName)
    {
        var stem = Path.GetFileNameWithoutExtension(exeName)?.Trim() ?? "";
        if (string.IsNullOrEmpty(stem))
        {
            return exeName;
        }

        var spaced = stem.Replace('_', ' ').Replace('-', ' ').Trim();
        if (spaced.Length == 0)
        {
            return stem;
        }

        // If entirely lowercase, TitleCase words nicely; otherwise preserve brand casing (e.g. "Cyberpunk2077", "OBS").
        if (spaced.All(c => !char.IsLetter(c) || char.IsLower(c)))
        {
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(spaced);
        }

        return char.IsLower(spaced[0])
            ? char.ToUpperInvariant(spaced[0]) + spaced[1..]
            : spaced;
    }

    private AppVisualInfo GetOrExtractByPath(string exePath, string? friendlyHint)
    {
        string normalizedPath;
        try
        {
            normalizedPath = Path.GetFullPath(exePath);
        }
        catch
        {
            normalizedPath = exePath.Trim();
        }

        var cleanExe = NormalizeExeName(Path.GetFileName(normalizedPath));
        if (!string.IsNullOrWhiteSpace(friendlyHint) && !string.IsNullOrEmpty(cleanExe))
        {
            _exeNameToFriendlyHint.TryAdd(cleanExe, friendlyHint);
        }

        if (_byFullPath.TryGetValue(normalizedPath, out var cached))
        {
            if (!string.IsNullOrEmpty(cleanExe))
            {
                _exeNameToPath.TryAdd(cleanExe, normalizedPath);
            }

            return cached;
        }

        _exeNameToFriendlyHint.TryGetValue(cleanExe, out var savedHint);
        var appName = ResolveFriendlyName(cleanExe, normalizedPath, friendlyHint ?? savedHint);
        var iconDataUrl = TryExtractPngDataUrl(normalizedPath);

        var created = new AppVisualInfo(cleanExe, normalizedPath, appName, iconDataUrl);
        _byFullPath[normalizedPath] = created;
        if (!string.IsNullOrEmpty(cleanExe))
        {
            _exeNameToPath[cleanExe] = normalizedPath;
        }

        return created;
    }

    private static string ResolveFriendlyName(string exeName, string? exePath, string? hint)
    {
        if (CuratedNames.TryGetValue(exeName, out var curated))
        {
            return curated;
        }

        if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
        {
            try
            {
                var vi = FileVersionInfo.GetVersionInfo(exePath);
                var candidate = CleanVersionName(vi.FileDescription) ?? CleanVersionName(vi.ProductName);
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Ignore inaccessible or malformed PE version blocks.
            }
        }

        if (!string.IsNullOrWhiteSpace(hint))
        {
            var cleanedHint = CleanShortcutHint(hint);
            if (!string.IsNullOrWhiteSpace(cleanedHint))
            {
                return cleanedHint;
            }
        }

        return PrettifyExeStem(exeName);
    }

    private static string? CleanVersionName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var s = raw.Trim();
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            s = s[..^4].Trim();
        }

        if (s.Length < 2
            || s.StartsWith("TODO:", StringComparison.OrdinalIgnoreCase)
            || s.Equals("Application", StringComparison.OrdinalIgnoreCase)
            || s.Equals("Bootstrap", StringComparison.OrdinalIgnoreCase)
            || s.Equals("Launcher", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return s;
    }

    private static string? CleanShortcutHint(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var s = raw.Trim();
        if (s.EndsWith(" - Shortcut", StringComparison.OrdinalIgnoreCase))
        {
            s = s[..^11].Trim();
        }

        return s.Length >= 2 ? s : null;
    }

    private static string NormalizeExeName(string? exeName)
    {
        if (string.IsNullOrWhiteSpace(exeName))
        {
            return "";
        }

        var file = Path.GetFileName(exeName.Trim());
        if (string.IsNullOrWhiteSpace(file))
        {
            return "";
        }

        return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? file
            : $"{file}.exe";
    }

    private static string? TryExtractPngDataUrl(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return null;
        }

        // 1. Prefer crisp 48x48 ARGB icon extraction directly from PE resources
        try
        {
            var hIcons = new IntPtr[1];
            var iconIds = new uint[1];
            var extracted = NativeMethods.PrivateExtractIconsW(
                exePath,
                0,
                IconPixelSize,
                IconPixelSize,
                hIcons,
                iconIds,
                1,
                0);

            if (extracted > 0 && extracted != uint.MaxValue && hIcons[0] != IntPtr.Zero)
            {
                try
                {
                    var encoded = TryEncodeHIconToPngDataUrl(hIcons[0]);
                    if (encoded is not null)
                    {
                        return encoded;
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(hIcons[0]);
                }
            }
        }
        catch
        {
            // Fall through to Shell icon lookup.
        }

        // 2. Fallback to Shell large associated icon
        try
        {
            var shfi = new NativeMethods.SHFILEINFO();
            var res = NativeMethods.SHGetFileInfo(
                exePath,
                0,
                ref shfi,
                (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(),
                NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON);

            if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
            {
                try
                {
                    var encoded = TryEncodeHIconToPngDataUrl(shfi.hIcon);
                    if (encoded is not null)
                    {
                        return encoded;
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(shfi.hIcon);
                }
            }
        }
        catch
        {
            // Fall through to GDI+ associated icon.
        }

        // 3. Final fallback via System.Drawing associated icon
        try
        {
            using var assoc = DrawingIcon.ExtractAssociatedIcon(exePath);
            if (assoc is not null)
            {
                return TryEncodeHIconToPngDataUrl(assoc.Handle);
            }
        }
        catch
        {
            // Give up cleanly; UI renders a crisp monochrome fallback badge.
        }

        return null;
    }

    private static string? TryEncodeHIconToPngDataUrl(IntPtr hIcon)
    {
        if (hIcon == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var bitmapSource = ImagingInterop.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            bitmapSource.Freeze();

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmapSource));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
        }
        catch
        {
            try
            {
                using var icon = DrawingIcon.FromHandle(hIcon);
                using var bmp = icon.ToBitmap();
                using var ms = new MemoryStream();
                bmp.Save(ms, ImageFormat.Png);
                return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
            }
            catch
            {
                return null;
            }
        }
    }

    private void RunDiscoveryWorker()
    {
        try
        {
            var candidates = new List<(string ExePath, string? Hint, int Priority)>(128);
            var seenExeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddCandidate(string? rawPath, string? hint, int priority)
            {
                if (string.IsNullOrWhiteSpace(rawPath))
                {
                    return;
                }

                var cleanPath = rawPath.Trim().Trim('"');
                if (!cleanPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(cleanPath))
                {
                    return;
                }

                var exeName = Path.GetFileName(cleanPath);
                if (IsExcludedCandidate(exeName, cleanPath, hint))
                {
                    return;
                }

                _exeNameToPath.TryAdd(exeName, cleanPath);
                if (!string.IsNullOrWhiteSpace(hint))
                {
                    _exeNameToFriendlyHint.TryAdd(exeName, hint);
                }

                if (seenExeNames.Add(exeName))
                {
                    candidates.Add((cleanPath, hint, priority));
                }
            }

            // 1. User Start Menu shortcuts (highest signal for desktop apps & games)
            ScanStartMenuFolder(
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                priority: 1,
                AddCandidate);

            // 2. LocalAppData\Programs (Cursor, VS Code, Obsidian, Notion, etc.) & Squirrel apps (Discord, Slack)
            ScanLocalPrograms(AddCandidate);

            // 3. Steam installed games via lightweight appmanifest_*.acf scan
            ScanSteamGames(AddCandidate);

            // 4. Common Start Menu shortcuts
            ScanStartMenuFolder(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                priority: 3,
                AddCandidate);

            // 5. Registry App Paths
            ScanRegistryAppPaths(Registry.CurrentUser, priority: 4, AddCandidate);
            ScanRegistryAppPaths(Registry.LocalMachine, priority: 5, AddCandidate);

            var curatedList = new List<AppVisualInfo>(MaxDiscoveredCatalogSize);
            foreach (var (exePath, hint, _) in candidates
                .OrderBy(c => c.Priority)
                .ThenBy(c => c.Hint ?? Path.GetFileNameWithoutExtension(c.ExePath), StringComparer.OrdinalIgnoreCase)
                .Take(MaxDiscoveredCatalogSize))
            {
                curatedList.Add(GetOrExtractByPath(exePath, hint));
            }

            _discoveredCatalog = curatedList
                .OrderBy(a => a.AppName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            CatalogUpdated?.Invoke();
        }
        catch
        {
            // Discovery is best-effort and must never crash the app.
        }
    }

    private static bool IsExcludedCandidate(string exeName, string fullPath, string? hint)
    {
        if (ExcludedUtilityExes.Contains(exeName))
        {
            return true;
        }

        var lowerExe = exeName.ToLowerInvariant();
        if (lowerExe.StartsWith("unins", StringComparison.Ordinal)
            || lowerExe.Contains("uninstall", StringComparison.Ordinal)
            || lowerExe.Contains("crash", StringComparison.Ordinal)
            || lowerExe.Contains("updater", StringComparison.Ordinal)
            || lowerExe.StartsWith("vc_redist", StringComparison.Ordinal))
        {
            return true;
        }

        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrEmpty(winDir)
            && fullPath.StartsWith(winDir, StringComparison.OrdinalIgnoreCase)
            && !CuratedNames.ContainsKey(exeName))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(hint))
        {
            var lowerHint = hint.ToLowerInvariant();
            foreach (var kw in ExcludedShortcutKeywords)
            {
                if (lowerHint.Contains(kw, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void ScanStartMenuFolder(
        string rootFolder,
        int priority,
        Action<string?, string?, int> onCandidate)
    {
        if (string.IsNullOrWhiteSpace(rootFolder) || !Directory.Exists(rootFolder))
        {
            return;
        }

        IEnumerable<string> lnkFiles;
        try
        {
            lnkFiles = Directory.EnumerateFiles(rootFolder, "*.lnk", SearchOption.AllDirectories).Take(220);
        }
        catch
        {
            return;
        }

        foreach (var lnk in lnkFiles)
        {
            var shortcutName = Path.GetFileNameWithoutExtension(lnk);
            if (string.IsNullOrWhiteSpace(shortcutName))
            {
                continue;
            }

            var lowerName = shortcutName.ToLowerInvariant();
            if (ExcludedShortcutKeywords.Any(k => lowerName.Contains(k, StringComparison.Ordinal)))
            {
                continue;
            }

            var resolved = TryResolveShortcutTarget(lnk);
            if (resolved is not null)
            {
                onCandidate(resolved, shortcutName, priority);
            }
        }
    }

    private static string? TryResolveShortcutTarget(string lnkPath)
    {
        object? linkObj = null;
        try
        {
            var clsid = new Guid("00021401-0000-0000-C000-000000000046");
            var shellLinkType = Type.GetTypeFromCLSID(clsid);
            if (shellLinkType is null)
            {
                return null;
            }

            linkObj = Activator.CreateInstance(shellLinkType);
            if (linkObj is not IPersistFile persistFile || linkObj is not IShellLinkW shellLink)
            {
                return null;
            }

            persistFile.Load(lnkPath, 0);
            var pathBuf = new StringBuilder(1024);
            shellLink.GetPath(pathBuf, pathBuf.Capacity, IntPtr.Zero, 0);
            var target = Environment.ExpandEnvironmentVariables(pathBuf.ToString().Trim());
            if (string.IsNullOrWhiteSpace(target))
            {
                return null;
            }

            // Squirrel apps (Discord, Slack, etc.) point shortcuts at Update.exe --processStart App.exe
            if (Path.GetFileName(target).Equals("Update.exe", StringComparison.OrdinalIgnoreCase))
            {
                var argsBuf = new StringBuilder(512);
                shellLink.GetArguments(argsBuf, argsBuf.Capacity);
                var args = argsBuf.ToString();
                var match = ProcessStartRegex().Match(args);
                if (match.Success)
                {
                    var squirrelExe = match.Groups[1].Value.Trim('"');
                    var parentDir = Path.GetDirectoryName(target);
                    if (parentDir is not null && Directory.Exists(parentDir))
                    {
                        var appExe = Directory
                            .EnumerateDirectories(parentDir, "app-*")
                            .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                            .Select(d => Path.Combine(d, squirrelExe))
                            .FirstOrDefault(File.Exists);
                        if (appExe is not null)
                        {
                            return appExe;
                        }
                    }
                }

                return null;
            }

            return target;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (linkObj is not null && Marshal.IsComObject(linkObj))
            {
                Marshal.FinalReleaseComObject(linkObj);
            }
        }
    }

    private static void ScanLocalPrograms(Action<string?, string?, int> onCandidate)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData) || !Directory.Exists(localAppData))
        {
            return;
        }

        var programsDir = Path.Combine(localAppData, "Programs");
        if (Directory.Exists(programsDir))
        {
            try
            {
                foreach (var appDir in Directory.EnumerateDirectories(programsDir).Take(40))
                {
                    foreach (var exe in Directory.EnumerateFiles(appDir, "*.exe", SearchOption.TopDirectoryOnly).Take(4))
                    {
                        onCandidate(exe, null, 2);
                    }
                }
            }
            catch
            {
                // Ignore directory permission errors.
            }
        }

        // Also check common Squirrel install folders directly (Discord, Slack, GitHubDesktop)
        foreach (var folderName in new[] { "Discord", "DiscordPTB", "slack", "GitHubDesktop" })
        {
            var root = Path.Combine(localAppData, folderName);
            if (!Directory.Exists(root))
            {
                continue;
            }

            try
            {
                var latestAppDir = Directory
                    .EnumerateDirectories(root, "app-*")
                    .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (latestAppDir is not null)
                {
                    foreach (var exe in Directory.EnumerateFiles(latestAppDir, "*.exe", SearchOption.TopDirectoryOnly).Take(4))
                    {
                        onCandidate(exe, null, 1);
                    }
                }
            }
            catch
            {
                // Ignore.
            }
        }
    }

    private static void ScanSteamGames(Action<string?, string?, int> onCandidate)
    {
        try
        {
            using var steamKey = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var steamPath = steamKey?.GetValue("SteamPath") as string;
            if (string.IsNullOrWhiteSpace(steamPath))
            {
                return;
            }

            steamPath = steamPath.Replace('/', '\\');
            var libraryPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steamPath };
            var vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdfPath))
            {
                foreach (Match m in VdfPathRegex().Matches(File.ReadAllText(vdfPath)))
                {
                    var libPath = m.Groups[1].Value.Replace(@"\\", @"\");
                    if (Directory.Exists(libPath))
                    {
                        libraryPaths.Add(libPath);
                    }
                }
            }

            foreach (var lib in libraryPaths)
            {
                var steamAppsDir = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(steamAppsDir))
                {
                    continue;
                }

                foreach (var acf in Directory.EnumerateFiles(steamAppsDir, "appmanifest_*.acf").Take(40))
                {
                    var content = File.ReadAllText(acf);
                    var gameName = ExtractVdfField(content, "name");
                    var installDir = ExtractVdfField(content, "installdir");
                    if (string.IsNullOrWhiteSpace(installDir)
                        || (gameName?.Contains("Steamworks", StringComparison.OrdinalIgnoreCase) ?? false)
                        || (gameName?.Contains("Proton", StringComparison.OrdinalIgnoreCase) ?? false))
                    {
                        continue;
                    }

                    var fullGameDir = Path.Combine(steamAppsDir, "common", installDir);
                    if (!Directory.Exists(fullGameDir))
                    {
                        continue;
                    }

                    var gameExe = PickPrimaryGameExecutable(fullGameDir);
                    if (gameExe is not null)
                    {
                        onCandidate(gameExe, gameName, 2);
                    }
                }
            }
        }
        catch
        {
            // Ignore Steam discovery errors.
        }
    }

    private static string? PickPrimaryGameExecutable(string gameDir)
    {
        try
        {
            var topExes = Directory
                .EnumerateFiles(gameDir, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(p => !IsExcludedCandidate(Path.GetFileName(p), p, null))
                .ToList();

            if (topExes.Count == 0)
            {
                // Many Unreal / modern games place the real Shipping/Game exe 1-2 levels deeper
                topExes = Directory
                    .EnumerateFiles(gameDir, "*.exe", SearchOption.AllDirectories)
                    .Take(25)
                    .Where(p => !IsExcludedCandidate(Path.GetFileName(p), p, null))
                    .ToList();
            }

            return topExes
                .OrderByDescending(p =>
                {
                    try
                    {
                        return new FileInfo(p).Length;
                    }
                    catch
                    {
                        return 0L;
                    }
                })
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private static string? ExtractVdfField(string vdf, string key)
    {
        var pattern = $"\"{Regex.Escape(key)}\"\\s+\"([^\"]+)\"";
        var m = Regex.Match(vdf, pattern, RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    private static void ScanRegistryAppPaths(
        RegistryKey root,
        int priority,
        Action<string?, string?, int> onCandidate)
    {
        try
        {
            using var appPaths = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
            if (appPaths is null)
            {
                return;
            }

            foreach (var subName in appPaths.GetSubKeyNames().Take(120))
            {
                if (!subName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                using var sub = appPaths.OpenSubKey(subName);
                var raw = sub?.GetValue(null) as string;
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    var expanded = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
                    onCandidate(expanded, null, priority);
                }
            }
        }
        catch
        {
            // Ignore registry permission issues.
        }
    }

    private static string? TryLookupRegistryAppPath(string exeName)
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var sub = root.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exeName}");
                var raw = sub?.GetValue(null) as string;
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    var expanded = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
                    if (File.Exists(expanded))
                    {
                        return expanded;
                    }
                }
            }
            catch
            {
                // Ignore.
            }
        }

        return null;
    }

    [GeneratedRegex(@"--processStart\s+(""[^""]+""|\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex ProcessStartRegex();

    [GeneratedRegex(@"""path""\s+""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex VdfPathRegex();

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
