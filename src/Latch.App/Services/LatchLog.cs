using System.IO;
using System.Text;

namespace Latch.App.Services;

/// <summary>Small rolling local log under %AppData%\Latch\logs. Not uploaded.</summary>
public static class LatchLog
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Sync = new();
    private static string? _logPath;

    public static string DirectoryPath { get; private set; } =
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Latch",
            "logs");

    public static void Initialize(string? directory = null)
    {
        lock (Sync)
        {
            DirectoryPath = string.IsNullOrWhiteSpace(directory)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Latch",
                    "logs")
                : directory;
            Directory.CreateDirectory(DirectoryPath);
            _logPath = Path.Combine(DirectoryPath, "latch.log");
        }
    }

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message) => Write("WARN", message, null);

    public static void Error(string message, Exception? exception = null) =>
        Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        try
        {
            lock (Sync)
            {
                if (_logPath is null)
                {
                    Initialize();
                }

                RollIfNeeded();
                var line = new StringBuilder()
                    .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
                    .Append(' ')
                    .Append(level)
                    .Append(' ')
                    .Append(message.ReplaceLineEndings(" "));
                if (exception is not null)
                {
                    line.Append(" | ").Append(exception.GetType().Name).Append(": ").Append(exception.Message);
                }

                File.AppendAllText(_logPath!, line.AppendLine().ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never take down the tray process.
        }
    }

    private static void RollIfNeeded()
    {
        if (_logPath is null || !File.Exists(_logPath))
        {
            return;
        }

        var info = new FileInfo(_logPath);
        if (info.Length < MaxBytes)
        {
            return;
        }

        var rolled = Path.Combine(DirectoryPath, "latch.prev.log");
        try
        {
            if (File.Exists(rolled))
            {
                File.Delete(rolled);
            }

            File.Move(_logPath, rolled);
        }
        catch
        {
            // Keep appending to the current file if roll fails.
        }
    }
}
