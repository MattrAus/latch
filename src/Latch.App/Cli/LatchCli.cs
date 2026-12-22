using Latch.App.Native;
using Latch.App.Services;

namespace Latch.App.Cli;

/// <summary>
/// Headless / one-shot CLI entry points for Latch.exe (--list-monitors, --apply-preset, --tile-all).
/// </summary>
internal static class LatchCli
{
    public static bool TryHandleEarly(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--list-monitors", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(a, "/list-monitors", StringComparison.OrdinalIgnoreCase)))
        {
            ListMonitors();
            return true;
        }

        if (args.Any(a => string.Equals(a, "--help", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(a, "-h", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(a, "/?")))
        {
            PrintHelp();
            return true;
        }

        return false;
    }

    public static void RunDeferred(AppServices services, string[] args)
    {
        var applyIdx = IndexOfFlag(args, "--apply-preset", "/apply-preset");
        if (applyIdx >= 0 && applyIdx + 1 < args.Length)
        {
            var name = args[applyIdx + 1].Trim().Trim('"');
            try
            {
                services.Controller.ApplyPresetAndFlash(name);
                Console.WriteLine($"Applied preset '{name}'.");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
            }
        }

        if (args.Any(a => string.Equals(a, "--tile-all", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(a, "/tile-all", StringComparison.OrdinalIgnoreCase)))
        {
            var placed = services.Snapper.TryTileAllOnMonitor(null, services.Borderless);
            Console.WriteLine(placed > 0
                ? $"Tiled {placed} window(s)."
                : "No windows to tile.");
        }

        if (args.Any(a => string.Equals(a, "--cycle", StringComparison.OrdinalIgnoreCase)))
        {
            var layout = services.Controller.CycleAndFlash(direction: 1);
            Console.WriteLine($"Cycled to '{layout.Name}'.");
        }
    }

    public static bool WantsDeferredCommand(string[] args) =>
        IndexOfFlag(args, "--apply-preset", "/apply-preset") >= 0
        || args.Any(a => string.Equals(a, "--tile-all", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(a, "/tile-all", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(a, "--cycle", StringComparison.OrdinalIgnoreCase));

    private static int IndexOfFlag(string[] args, params string[] flags)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (flags.Any(f => string.Equals(args[i], f, StringComparison.OrdinalIgnoreCase)))
            {
                return i;
            }
        }

        return -1;
    }

    private static void ListMonitors()
    {
        var monitors = new MonitorService().GetMonitors();
        if (monitors.Count == 0)
        {
            Console.WriteLine("No monitors found.");
            return;
        }

        foreach (var m in monitors)
        {
            Console.WriteLine(
                $"{m.Key}\t{m.Bounds.Width}x{m.Bounds.Height}\twork={m.WorkArea.Width}x{m.WorkArea.Height}\t{(m.IsPrimary ? "primary" : "")}\t{m.DeviceName}");
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            Latch CLI
              Latch.exe --list-monitors
              Latch.exe --apply-preset "Two-way horizontal"
              Latch.exe --tile-all
              Latch.exe --cycle
              Latch.exe --help
            """);
    }
}
