using Latch.Core.Config;

namespace Latch.Core.Tests;

public class ConfigRecoveryTests
{
    [Fact]
    public void ConfigSerializer_DefaultsReceiveBetaUpdatesToFalse()
    {
        var config = ConfigMigrator.CreateFactoryDefault();
        Assert.False(config.Updates.ReceiveBetaUpdates);

        var partial = ConfigSerializer.Deserialize("""{"updates":{"checkOnStartup":true}}""");
        Assert.False(partial.Updates.ReceiveBetaUpdates);
    }

    [Fact]
    public void ConfigSerializer_RoundTripsSchemaVersion()
    {
        var config = ConfigMigrator.CreateFactoryDefault();
        config.General.ZoneGapPx = 12;

        var json = ConfigSerializer.Serialize(config);
        var loaded = ConfigSerializer.Deserialize(json);

        Assert.Equal(ConfigMigrator.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal(12, loaded.General.ZoneGapPx);
        Assert.Empty(loaded.AppRules);
    }

    [Fact]
    public void NormalizeAndMigrate_UpgradesLegacyDragSnapFields()
    {
        var config = new LatchConfig
        {
            SchemaVersion = 0,
            General = new GeneralSettingsDto
            {
                DragSnapMode = "disabled",
            },
        };

        var changed = ConfigMigrator.NormalizeAndMigrate(config);

        Assert.True(changed);
        Assert.Equal(ConfigMigrator.CurrentSchemaVersion, config.SchemaVersion);
        Assert.False(config.General.DragSnapEnabled);
        Assert.Null(config.General.DragSnapMode);
        Assert.Null(config.General.ShiftDragSnap);
    }

    [Fact]
    public void Load_RestoresBackupWhenPrimaryIsCorrupt()
    {
        var dir = CreateTempDir();
        try
        {
            var path = Path.Combine(dir, "config.json");
            var good = ConfigMigrator.CreateFactoryDefault();
            good.General.ZoneGapPx = 6;
            ConfigFileStore.Save(path, good);

            File.WriteAllText(path, "{ this is not json");

            var result = ConfigFileStore.Load(path);

            Assert.Equal(6, result.Config.General.ZoneGapPx);
            Assert.Contains("backup", result.RecoveryMessage, StringComparison.OrdinalIgnoreCase);
            Assert.True(Directory.EnumerateFiles(dir, "config.json.corrupt-*").Any());
            Assert.Equal(6, ConfigSerializer.Deserialize(File.ReadAllText(path)).General.ZoneGapPx);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_MissingFile_WritesFactoryDefault()
    {
        var dir = CreateTempDir();
        try
        {
            var path = Path.Combine(dir, "config.json");
            var result = ConfigFileStore.Load(path);

            Assert.True(result.ShouldPersist);
            Assert.Null(result.RecoveryMessage);
            Assert.Equal(ConfigMigrator.CurrentSchemaVersion, result.Config.SchemaVersion);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_EmptyFile_IsTreatedAsCorrupt()
    {
        var dir = CreateTempDir();
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, "   ");

            var result = ConfigFileStore.Load(path);

            Assert.Contains("default", result.RecoveryMessage, StringComparison.OrdinalIgnoreCase);
            Assert.True(Directory.EnumerateFiles(dir, "config.json.corrupt-*").Any());
            Assert.Equal(ConfigMigrator.CurrentSchemaVersion, result.Config.SchemaVersion);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void NormalizeAndMigrate_MapsLegacyTargetZoneRole()
    {
        var config = new LatchConfig
        {
            SchemaVersion = 0,
            AppRules =
            [
                new AppLayoutRuleDto
                {
                    ExeName = "Discord.exe",
                    PresetName = "Two on the right",
                    TargetZoneRole = "pocket",
                },
            ],
        };

        var changed = ConfigMigrator.NormalizeAndMigrate(config);

        Assert.True(changed);
        Assert.Equal(1, config.AppRules[0].TargetZoneIndex);
        Assert.Null(config.AppRules[0].TargetZoneRole);
        Assert.Equal(ConfigMigrator.CurrentSchemaVersion, config.SchemaVersion);
    }

    [Fact]
    public void NormalizeAndMigrate_FillsMissingCollections()
    {
        var config = new LatchConfig
        {
            SchemaVersion = 1,
            General = null!,
            AppRules = null!,
            CustomPresets = null!,
            Shortcuts = null!,
        };

        ConfigMigrator.NormalizeAndMigrate(config);

        Assert.NotNull(config.General);
        Assert.NotNull(config.AppRules);
        Assert.NotNull(config.CustomPresets);
        Assert.NotNull(config.Shortcuts);
        Assert.NotNull(config.ActiveLayouts);
        Assert.NotNull(config.DefaultLayouts);
    }

    [Fact]
    public void Load_WritesDefaultsWhenPrimaryAndBackupAreCorrupt()
    {
        var dir = CreateTempDir();
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, "not-json");
            File.WriteAllText(ConfigFileStore.BackupPath(path), "also-not-json");

            var result = ConfigFileStore.Load(path);

            Assert.Contains("default", result.RecoveryMessage, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(ConfigMigrator.CurrentSchemaVersion, result.Config.SchemaVersion);
            Assert.True(Directory.EnumerateFiles(dir, "config.json.corrupt-*").Any());
            Assert.True(File.Exists(path));
            Assert.Equal("not-json", File.ReadAllText(Directory.EnumerateFiles(dir, "config.json.corrupt-*").Single()));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "latch-config-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
