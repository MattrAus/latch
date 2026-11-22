using Latch.Core.Config;
using Latch.Core.Layout;
using Latch.Core.Presets;
using Latch.Core.Recipes;
using Latch.Core.Regions;

namespace Latch.Core.Tests;

public class CrudTests
{
    [Fact]
    public void LayoutSession_CreateRenameRemovePreset_KeepsActiveInSync()
    {
        var session = new LayoutSession();
        var custom = RegionLayout.FromSplit("Stream Layout", SplitNode.LeafSplit(SplitOrientation.Horizontal, 0.3));

        session.AddOrReplacePreset(custom);
        session.SetActive("DISPLAY1", custom);
        Assert.Equal("Stream Layout", session.GetActive("DISPLAY1").Name);

        Assert.True(session.RenamePreset("Stream Layout", "Coding + Stream"));
        Assert.Equal("Coding + Stream", session.GetActive("DISPLAY1").Name);
        Assert.Null(session.FindPreset("Stream Layout"));
        Assert.NotNull(session.FindPreset("Coding + Stream"));

        Assert.True(session.RemoveCustomPreset("Coding + Stream"));
        Assert.Equal("Two-way horizontal", session.GetActive("DISPLAY1").Name);
    }

    [Fact]
    public void RecipeStore_UpsertWithOriginalExe_RenamesInPlaceWithoutDuplicate()
    {
        var store = new RecipeStore();
        store.Upsert(new AppLayoutRule
        {
            ExeName = "Discrod.exe",
            PresetName = "Stream Layout",
            TargetZoneIndex = 1,
            SnapMode = AppSnapMode.Soft,
        });

        store.Upsert(
            new AppLayoutRule
            {
                ExeName = "Discord.exe",
                PresetName = "Stream Layout",
                TargetZoneIndex = 0,
                SnapMode = AppSnapMode.Soft,
            },
            originalExeName: "Discrod.exe");

        Assert.Single(store.Rules);
        Assert.Equal("Discord.exe", store.Rules[0].ExeName);
        Assert.Equal(0, store.Rules[0].TargetZoneIndex);

        store.RenamePresetReferences("Stream Layout", "Coding + Stream");
        Assert.Equal("Coding + Stream", store.Rules[0].PresetName);

        Assert.True(store.RemoveByExe("Discord.exe"));
        Assert.Empty(store.Rules);
    }

    [Fact]
    public void ConfigSerializer_PreservesOptionalRuleExePath()
    {
        var cfg = new LatchConfig
        {
            AppRules =
            [
                new AppLayoutRuleDto
                {
                    ExeName = "eldenring.exe",
                    ExePath = @"D:\Games\EldenRing\Game\eldenring.exe",
                    PresetName = "Ultra-wide three-way",
                    TargetZoneIndex = 1,
                    SnapMode = "forceBorderless",
                    ForceSeconds = 0,
                },
            ],
        };

        var json = ConfigSerializer.Serialize(cfg);
        var loaded = ConfigSerializer.Deserialize(json);
        var rule = loaded.AppRules[0].ToRule();

        Assert.Equal("eldenring.exe", rule.ExeName);
        Assert.Equal(@"D:\Games\EldenRing\Game\eldenring.exe", rule.ExePath);
        Assert.Equal(AppSnapMode.ForceBorderless, rule.SnapMode);
        Assert.Equal(0, rule.ForceSeconds);
    }

    [Fact]
    public void ConfigSerializer_RoundTripsOnboardingStartupAndTelemetry()
    {
        var cfg = new LatchConfig
        {
            General = new GeneralSettingsDto
            {
                FirstRunCompleted = true,
                StartWithWindows = true,
                AlwaysRunAsAdmin = true,
            },
            Telemetry = new TelemetrySettingsDto
            {
                Enabled = true,
                InstallId = "11111111-2222-4333-8444-555555555555",
                LastReportedVersion = "0.1.0",
            },
        };

        var json = ConfigSerializer.Serialize(cfg);
        var loaded = ConfigSerializer.Deserialize(json);

        Assert.True(loaded.General.FirstRunCompleted);
        Assert.True(loaded.General.StartWithWindows);
        Assert.True(loaded.General.AlwaysRunAsAdmin);
        Assert.True(loaded.Telemetry.Enabled);
        Assert.Equal("11111111-2222-4333-8444-555555555555", loaded.Telemetry.InstallId);
        Assert.Equal("0.1.0", loaded.Telemetry.LastReportedVersion);
    }

    [Fact]
    public async Task LayoutSession_ConcurrentReadsAndWrites_RemainThreadSafe()
    {
        var session = new LayoutSession();
        var workArea = new RegionRect(0, 0, 2560, 1440);

        var readers = Enumerable.Range(0, 4).Select(workerId => Task.Run(() =>
        {
            for (var i = 0; i < 400; i++)
            {
                var monKey = $"DISPLAY{(i % 3) + 1}_{workerId % 2}";
                var active = session.GetActive(monKey, workArea);
                var leaves = RegionGeometry.Flatten(active, workArea);
                Assert.NotEmpty(leaves);
                _ = session.Presets.Count;
            }
        }));

        var writer = Task.Run(() =>
        {
            for (var i = 0; i < 150; i++)
            {
                var custom = RegionLayout.FromSplit($"Temp {i % 5}", SplitNode.LeafSplit(SplitOrientation.Horizontal, 0.4));
                session.AddOrReplacePreset(custom);
                session.CyclePresets("DISPLAY1_0");
                session.RemoveCustomPreset($"Temp {(i + 2) % 5}");
            }
        });

        await Task.WhenAll([.. readers, writer]);
    }
}
