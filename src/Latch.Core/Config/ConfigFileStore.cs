using System.Text;

namespace Latch.Core.Config;

public sealed record ConfigLoadResult(
    LatchConfig Config,
    string? RecoveryMessage,
    bool ShouldPersist);

public static class ConfigFileStore
{
    public static string BackupPath(string configPath) => configPath + ".bak";

    public static ConfigLoadResult Load(string configPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);

        if (!File.Exists(configPath))
        {
            return new ConfigLoadResult(ConfigMigrator.CreateFactoryDefault(), null, ShouldPersist: true);
        }

        if (TryRead(configPath, out var loaded, out var persist))
        {
            return new ConfigLoadResult(loaded, null, persist);
        }

        PreserveCorruptFile(configPath);

        var backupPath = BackupPath(configPath);
        if (File.Exists(backupPath) && TryRead(backupPath, out var restored, out _))
        {
            WriteAtomic(configPath, ConfigSerializer.Serialize(restored));
            return new ConfigLoadResult(
                restored,
                "Settings file was damaged. Latch restored the last backup.",
                ShouldPersist: true);
        }

        var defaults = ConfigMigrator.CreateFactoryDefault();
        WriteAtomic(configPath, ConfigSerializer.Serialize(defaults));
        return new ConfigLoadResult(
            defaults,
            "Settings file was damaged. Latch restored default settings. The damaged file was kept beside config.json.",
            ShouldPersist: false);
    }

    public static void Save(string configPath, LatchConfig config)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);
        ArgumentNullException.ThrowIfNull(config);

        ConfigMigrator.NormalizeAndMigrate(config);
        var dir = Path.GetDirectoryName(configPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var serialized = ConfigSerializer.Serialize(config);
        WriteAtomic(configPath, serialized);

        try
        {
            File.Copy(configPath, BackupPath(configPath), overwrite: true);
        }
        catch
        {
            // Backup is best-effort; the primary file was already written.
        }
    }

    private static bool TryRead(string path, out LatchConfig config, out bool shouldPersist)
    {
        config = ConfigMigrator.CreateFactoryDefault();
        shouldPersist = false;
        try
        {
            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            var parsed = ConfigSerializer.Deserialize(json);
            shouldPersist = ConfigMigrator.NormalizeAndMigrate(parsed);
            config = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void PreserveCorruptFile(string configPath)
    {
        try
        {
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            var corruptPath = $"{configPath}.corrupt-{stamp}";
            File.Copy(configPath, corruptPath, overwrite: true);
        }
        catch
        {
            // Keep going so startup can still recover from backup or defaults.
        }
    }

    private static void WriteAtomic(string configPath, string serialized)
    {
        var tmpPath = $"{configPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmpPath, serialized, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tmpPath, configPath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tmpPath))
                {
                    File.Delete(tmpPath);
                }
            }
            catch
            {
                // Ignore cleanup error.
            }

            File.WriteAllText(configPath, serialized);
        }
    }
}
