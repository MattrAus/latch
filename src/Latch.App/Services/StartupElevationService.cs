using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using Latch.App.Native;
using Microsoft.Win32;

namespace Latch.App.Services;

/// <summary>
/// Manages "Start with Windows" (HKCU\...\Run when standard, or a Highest-privilege Logon
/// Scheduled Task when AlwaysRunAsAdmin is enabled so Windows never blocks login auto-start)
/// and on-demand UAC elevation relaunches.
/// </summary>
public sealed class StartupElevationService
{
    private const string RunRegistryKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "Latch";
    private const string ScheduledTaskName = "LatchStartup";
    public const string MinimizedArg = "--minimized";
    public const string ElevatedRelaunchArg = "--elevated-relaunch";
    public const string FlashLayoutsAfterSetupArg = "--flash-layouts-after-setup";

    public bool IsElevated => Elevation.IsCurrentProcessElevated();

    public bool ApplyStartupRegistration(bool startWithWindows, bool alwaysRunAsAdmin, out string? warning)
    {
        warning = null;
        var exePath = ResolveExecutablePath();
        if (!IsSafeLocalExecutablePath(exePath))
        {
            warning = "Could not resolve a safe local Latch executable path for startup registration.";
            return false;
        }

        if (!startWithWindows)
        {
            RemoveRunRegistryValue();
            DeleteScheduledTaskIfExists();
            return true;
        }

        if (alwaysRunAsAdmin)
        {
            RemoveRunRegistryValue();
            if (!IsElevated)
            {
                // Scheduled Task with /RL HIGHEST requires elevation; will be finalized once elevated.
                warning = "Elevated logon task will finish registering once Latch runs as Administrator.";
                return false;
            }

            if (!CreateHighestLogonTask(exePath, out var taskError))
            {
                warning = $"Could not register elevated startup task: {taskError}";
                return false;
            }

            return true;
        }

        DeleteScheduledTaskIfExists();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKeyPath, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunRegistryKeyPath, writable: true);
            key.SetValue(RunValueName, $"\"{exePath}\" {MinimizedArg}", RegistryValueKind.String);
            return true;
        }
        catch (Exception ex)
        {
            warning = $"Could not update startup registry key: {ex.Message}";
            return false;
        }
    }

    public bool TryStartElevatedInstance(IEnumerable<string>? passthroughArgs = null)
    {
        var exePath = ResolveExecutablePath();
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return false;
        }

        var args = new List<string> { ElevatedRelaunchArg };
        if (passthroughArgs is not null)
        {
            foreach (var a in passthroughArgs)
            {
                if (!string.Equals(a, ElevatedRelaunchArg, StringComparison.OrdinalIgnoreCase))
                {
                    args.Add(a);
                }
            }
        }

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = string.Join(" ", args.Select(QuoteIfNeeded)),
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory,
            UseShellExecute = true,
            Verb = "runas",
        };

        try
        {
            using var started = Process.Start(psi);
            return started is not null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // User cancelled the UAC prompt.
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static string? ResolveExecutablePath()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath)
            && !Path.GetFileName(processPath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }

        var candidate = Path.Combine(AppContext.BaseDirectory, "Latch.exe");
        return File.Exists(candidate) ? candidate : processPath;
    }

    private static void RemoveRunRegistryValue()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKeyPath, writable: true);
            key?.DeleteValue(RunValueName, throwOnMissingValue: false);
        }
        catch
        {
            // Best effort cleanup.
        }
    }

    private static bool IsSafeLocalExecutablePath([NotNullWhen(true)] string? exePath) =>
        !string.IsNullOrWhiteSpace(exePath)
        && !exePath.Contains('"')
        && !exePath.Any(char.IsControl)
        && !exePath.StartsWith(@"\\", StringComparison.Ordinal)
        && Path.IsPathFullyQualified(exePath)
        && File.Exists(exePath);

    private static string ResolveSchtasksPath() =>
        Path.Combine(Environment.SystemDirectory, "schtasks.exe");

    private static bool CreateHighestLogonTask(string exePath, out string error)
    {
        error = "";
        if (!IsSafeLocalExecutablePath(exePath))
        {
            error = "Refused unsafe or network executable path for elevated logon task.";
            return false;
        }

        var tr = $"\\\"{exePath}\\\" {MinimizedArg}";
        var psi = new ProcessStartInfo
        {
            FileName = ResolveSchtasksPath(),
            Arguments = $"/Create /TN \"{ScheduledTaskName}\" /TR \"{tr}\" /SC ONLOGON /RL HIGHEST /F",
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };

        try
        {
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                error = "Failed to start schtasks.exe";
                return false;
            }

            proc.WaitForExit(5000);
            if (proc.ExitCode == 0)
            {
                return true;
            }

            error = proc.StandardError.ReadToEnd().Trim();
            if (string.IsNullOrEmpty(error))
            {
                error = $"Exit code {proc.ExitCode}";
            }

            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static void DeleteScheduledTaskIfExists()
    {
        var psi = new ProcessStartInfo
        {
            FileName = ResolveSchtasksPath(),
            Arguments = $"/Delete /TN \"{ScheduledTaskName}\" /F",
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };

        try
        {
            using var proc = Process.Start(psi);
            proc?.WaitForExit(3000);
        }
        catch
        {
            // Ignore when task does not exist.
        }
    }

    private static string QuoteIfNeeded(string arg) =>
        arg.Contains(' ') ? $"\"{arg}\"" : arg;
}
