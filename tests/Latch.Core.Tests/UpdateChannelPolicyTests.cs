using Latch.Core.Config;

namespace Latch.Core.Tests;

public class UpdateChannelPolicyTests
{
    [Theory]
    [InlineData("1.1.0-beta.1", true)]
    [InlineData("1.1.0-alpha.2", true)]
    [InlineData("1.1.0-rc.1", true)]
    [InlineData("1.1.0-BETA.3", true)]
    [InlineData("1.0.1", false)]
    [InlineData("0.1.4", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsPrereleaseVersion_DetectsExpectedLabels(string? version, bool expected)
    {
        Assert.Equal(expected, UpdateChannelPolicy.IsPrereleaseVersion(version));
    }

    [Fact]
    public void StableDefault_ExcludesPrereleasesAndDisallowsDowngrade()
    {
        Assert.False(UpdateChannelPolicy.ShouldIncludePrereleases(receiveBetaUpdates: false));
        Assert.False(UpdateChannelPolicy.ShouldAllowVersionDowngrade(receiveBetaUpdates: false, "1.0.1"));
        Assert.True(UpdateChannelPolicy.IsEligibleStagedVersion(receiveBetaUpdates: false, "1.0.2"));
        Assert.False(UpdateChannelPolicy.IsEligibleStagedVersion(receiveBetaUpdates: false, "1.1.0-beta.1"));
    }

    [Fact]
    public void OptInBeta_IncludesPrereleasesAndDisallowsDowngrade()
    {
        Assert.True(UpdateChannelPolicy.ShouldIncludePrereleases(receiveBetaUpdates: true));
        Assert.False(UpdateChannelPolicy.ShouldAllowVersionDowngrade(receiveBetaUpdates: true, "1.0.1"));
        Assert.False(UpdateChannelPolicy.ShouldAllowVersionDowngrade(receiveBetaUpdates: true, "1.1.0-beta.1"));
        Assert.True(UpdateChannelPolicy.IsEligibleStagedVersion(receiveBetaUpdates: true, "1.1.0-beta.1"));
    }

    [Fact]
    public void LeavingBetaBuild_QueriesStableOnlyAndAllowsDowngrade()
    {
        Assert.False(UpdateChannelPolicy.ShouldIncludePrereleases(receiveBetaUpdates: false));
        Assert.True(UpdateChannelPolicy.ShouldAllowVersionDowngrade(receiveBetaUpdates: false, "1.1.0-beta.1"));
        Assert.True(UpdateChannelPolicy.IsEligibleStagedVersion(receiveBetaUpdates: false, "1.0.1"));
        Assert.False(UpdateChannelPolicy.IsEligibleStagedVersion(receiveBetaUpdates: false, "1.1.0-beta.2"));
    }
}
