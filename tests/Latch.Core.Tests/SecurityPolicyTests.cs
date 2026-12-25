using Latch.Core.Config;

namespace Latch.Core.Tests;

public class SecurityPolicyTests
{
    private const string DefaultUrl = "https://latch-telemetry.mtr.gg/v1/event";

    [Fact]
    public void TelemetryEndpoint_AllowsBuiltinAndRealLoopbackOnly()
    {
        Assert.Equal(DefaultUrl, TelemetryEndpointPolicy.Resolve(null, DefaultUrl));
        Assert.Equal(DefaultUrl, TelemetryEndpointPolicy.Resolve("https://203.0.113.10/collect", DefaultUrl));
        Assert.Equal(DefaultUrl, TelemetryEndpointPolicy.Resolve("http://localhost.example/collect", DefaultUrl));
        Assert.Equal("http://127.0.0.1:8787/v1/event", TelemetryEndpointPolicy.Resolve("http://127.0.0.1:8787/v1/event", DefaultUrl));
        Assert.Equal("http://localhost:8787/v1/event", TelemetryEndpointPolicy.Resolve("http://localhost:8787/v1/event", DefaultUrl));
    }

    [Fact]
    public void TelemetryEndpoint_SendsIngestTokenOnlyToHttpsDefaultEndpoint()
    {
        Assert.True(TelemetryEndpointPolicy.ShouldSendIngestToken(DefaultUrl, DefaultUrl));
        Assert.False(TelemetryEndpointPolicy.ShouldSendIngestToken("http://127.0.0.1:8787/v1/event", DefaultUrl));
        Assert.False(TelemetryEndpointPolicy.ShouldSendIngestToken("http://localhost:8787/v1/event", DefaultUrl));
        Assert.False(TelemetryEndpointPolicy.ShouldSendIngestToken("http://latch-telemetry.mtr.gg/v1/event", "http://latch-telemetry.mtr.gg/v1/event"));
    }

    [Fact]
    public void TelemetryEndpoint_AllowsForgetSiblingOfBuiltinOrLoopback()
    {
        Assert.Equal("https://latch-telemetry.mtr.gg/v1/forget", TelemetryEndpointPolicy.ForgetUrlFromEventUrl(DefaultUrl));
        Assert.True(TelemetryEndpointPolicy.IsAllowedForget("https://latch-telemetry.mtr.gg/v1/forget", DefaultUrl));
        Assert.True(TelemetryEndpointPolicy.IsAllowedForget("http://127.0.0.1:8787/v1/forget", DefaultUrl));
        Assert.False(TelemetryEndpointPolicy.IsAllowedForget("https://203.0.113.10/v1/forget", DefaultUrl));
        Assert.True(TelemetryEndpointPolicy.ShouldSendIngestToken("https://latch-telemetry.mtr.gg/v1/forget", "https://latch-telemetry.mtr.gg/v1/forget"));
    }

    [Fact]
    public void PrivilegedDigest_ChangesWhenARuleChanges()
    {
        var config = new LatchConfig
        {
            General = new GeneralSettingsDto { AlwaysRunAsAdmin = true },
            AppRules =
            [
                new AppLayoutRuleDto { ExeName = "Game.exe", SnapMode = "soft", StealFocus = false },
            ],
        };

        var before = PrivilegedConfigDigest.Compute(config);
        config.AppRules[0].SnapMode = "forceBorderless";
        var after = PrivilegedConfigDigest.Compute(config);

        Assert.Equal(32, before.Length);
        Assert.NotEqual(Convert.ToHexString(before), Convert.ToHexString(after));
    }

    [Fact]
    public void PrivilegedDigest_IgnoresRuleOrder()
    {
        var first = new LatchConfig
        {
            AppRules =
            [
                new AppLayoutRuleDto { ExeName = "B.exe" },
                new AppLayoutRuleDto { ExeName = "A.exe" },
            ],
        };
        var second = new LatchConfig
        {
            AppRules =
            [
                new AppLayoutRuleDto { ExeName = "A.exe" },
                new AppLayoutRuleDto { ExeName = "B.exe" },
            ],
        };

        Assert.Equal(
            Convert.ToHexString(PrivilegedConfigDigest.Compute(first)),
            Convert.ToHexString(PrivilegedConfigDigest.Compute(second)));
    }
}
