using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Latch.App.Native;

namespace Latch.App.Services;

/// <summary>
/// Keeps Windows shell identity (Start Menu / Desktop shortcuts) on the same
/// accent-colored Latch mark used by the tray and WM_SETICON taskbar button.
/// Writes a stable %LOCALAPPDATA%\Latch\brand.ico and retargets shortcut IconLocation
/// so Velopack pack files (embedded Latch.exe ApplicationIcon) stay untouched.
/// </summary>
public static class LatchShellBrandIcon
{
    private static readonly object Sync = new();

    public static string BrandDirectory
    {
        get
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "Latch");
        }
    }

    /// <summary>
    /// Stable path used when a single brand.ico is preferred; accent-keyed files are
    /// written alongside so Explorer locks on the previous .ico do not block updates.
    /// </summary>
    public static string BrandIcoPath => Path.Combine(BrandDirectory, "brand.ico");

    /// <summary>
    /// Best-effort: write accent brand.ico, point Latch shortcuts at it, refresh Explorer.
    /// Safe to call repeatedly (startup + theme changes). Never mutates pack Assets.
    /// </summary>
    public static void Apply(WindowsThemeService theme)
    {
        try
        {
            var palette = LatchBrandIcon.PaletteFor(theme);
            var key =
                $"{(theme.IsDarkTheme ? 'D' : 'L')}-{palette.Accent.R:X2}{palette.Accent.G:X2}{palette.Accent.B:X2}";

            lock (Sync)
            {
                Directory.CreateDirectory(BrandDirectory);
                var keyedPath = Path.Combine(BrandDirectory, $"brand-{key}.ico");
                var needsWrite = !File.Exists(keyedPath);
                if (needsWrite)
                {
                    LatchBrandIcon.SaveIcon(keyedPath, palette);
                }

                // Also keep brand.ico as the canonical current copy for tooling/docs.
                try
                {
                    File.Copy(keyedPath, BrandIcoPath, overwrite: true);
                }
                catch
                {
                    // brand.ico may be locked; keyed file + shortcut IconLocation still work.
                }

                var updatedAny = false;
                foreach (var lnk in EnumerateLatchShortcutPaths())
                {
                    if (TrySetShortcutIcon(lnk, keyedPath))
                    {
                        updatedAny = true;
                        NotifyShortcutChanged(lnk);
                    }
                }

                CleanupStaleBrandIcons(keyedPath);

                if (needsWrite || updatedAny)
                {
                    NativeMethods.SHChangeNotify(
                        NativeMethods.SHCNE_ASSOCCHANGED,
                        NativeMethods.SHCNF_IDLIST,
                        IntPtr.Zero,
                        IntPtr.Zero);
                }
            }
        }
        catch
        {
            // Shell branding is best-effort; never block tray/taskbar icon updates.
        }
    }

    private static void CleanupStaleBrandIcons(string keepPath)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(BrandDirectory, "brand-*.ico"))
            {
                if (string.Equals(file, keepPath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    File.Delete(file);
                }
                catch
                {
                    // Still referenced/locked by Explorer — leave for a later pass.
                }
            }
        }
        catch
        {
            // Ignore cleanup failures.
        }
    }

    private static IEnumerable<string> EnumerateLatchShortcutPaths()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in ShortcutSearchRoots())
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories);
            }
            catch
            {
                continue;
            }

            foreach (var lnk in files)
            {
                var name = Path.GetFileNameWithoutExtension(lnk);
                if (name is null
                    || !name.Contains("Latch", StringComparison.OrdinalIgnoreCase)
                    || !seen.Add(lnk))
                {
                    continue;
                }

                yield return lnk;
            }
        }
    }

    private static IEnumerable<string> ShortcutSearchRoots()
    {
        yield return Environment.GetFolderPath(Environment.SpecialFolder.StartMenu);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

        var commonStart = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu);
        if (!string.IsNullOrWhiteSpace(commonStart))
        {
            yield return commonStart;
        }
    }

    private static bool TrySetShortcutIcon(string lnkPath, string iconPath)
    {
        object? linkObj = null;
        try
        {
            var shellLinkType = Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"));
            if (shellLinkType is null)
            {
                return false;
            }

            linkObj = Activator.CreateInstance(shellLinkType);
            if (linkObj is not IPersistFile persistFile || linkObj is not IShellLinkW shellLink)
            {
                return false;
            }

            persistFile.Load(lnkPath, 0);

            var targetBuf = new StringBuilder(1024);
            shellLink.GetPath(targetBuf, targetBuf.Capacity, IntPtr.Zero, 0);
            var target = Environment.ExpandEnvironmentVariables(targetBuf.ToString().Trim());
            if (!IsLatchExecutableTarget(target))
            {
                return false;
            }

            var iconBuf = new StringBuilder(1024);
            shellLink.GetIconLocation(iconBuf, iconBuf.Capacity, out var iconIndex);
            var currentIcon = iconBuf.ToString().Trim();
            if (string.Equals(currentIcon, iconPath, StringComparison.OrdinalIgnoreCase) && iconIndex == 0)
            {
                return false;
            }

            shellLink.SetIconLocation(iconPath, 0);
            persistFile.Save(lnkPath, true);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (linkObj is not null && Marshal.IsComObject(linkObj))
            {
                Marshal.FinalReleaseComObject(linkObj);
            }
        }
    }

    private static bool IsLatchExecutableTarget(string? target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return false;
        }

        var fileName = Path.GetFileName(target);
        if (!fileName.Equals("Latch.exe", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Prefer install-tree targets; still accept any Latch.exe named shortcut.
        return target.Contains($"{Path.DirectorySeparatorChar}Latch{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
               || target.Contains($"{Path.AltDirectorySeparatorChar}Latch{Path.AltDirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
               || File.Exists(target);
    }

    private static void NotifyShortcutChanged(string lnkPath)
    {
        var ptr = Marshal.StringToHGlobalUni(lnkPath);
        try
        {
            NativeMethods.SHChangeNotify(
                NativeMethods.SHCNE_UPDATEITEM,
                NativeMethods.SHCNF_PATHW | NativeMethods.SHCNF_FLUSH,
                ptr,
                IntPtr.Zero);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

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
