using Latch.Core.Config;

namespace Latch.Core.Tests;

public class UserDataCleanupTests
{
    [Fact]
    public void CleanupAfterUninstall_DeletesWebView2AndKeepsConfig()
    {
        var root = CreateTempRoot();
        try
        {
            var local = Path.Combine(root, "Local");
            var roaming = Path.Combine(root, "Roaming");
            var webView = UserDataCleanup.WebView2Directory(local);
            var config = UserDataCleanup.ConfigPath(roaming);
            Directory.CreateDirectory(webView);
            Directory.CreateDirectory(Path.GetDirectoryName(config)!);
            File.WriteAllText(Path.Combine(webView, "cache.bin"), "cache");
            File.WriteAllText(config, """{"schemaVersion":1}""");

            var result = UserDataCleanup.CleanupAfterUninstall(local, roaming);

            Assert.True(result.DeletedWebView2);
            Assert.False(result.DeletedRoamingConfig);
            Assert.Empty(result.Errors);
            Assert.False(Directory.Exists(webView));
            Assert.True(File.Exists(config));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void PurgeUserData_RemovesRoamingConfigAndWebView2()
    {
        var root = CreateTempRoot();
        try
        {
            var local = Path.Combine(root, "Local");
            var roaming = Path.Combine(root, "Roaming");
            var webView = UserDataCleanup.WebView2Directory(local);
            var roamingDir = UserDataCleanup.RoamingAppDirectory(roaming);
            Directory.CreateDirectory(webView);
            Directory.CreateDirectory(roamingDir);
            File.WriteAllText(UserDataCleanup.ConfigPath(roaming), "{}");

            var result = UserDataCleanup.PurgeUserData(local, roaming);

            Assert.True(result.DeletedWebView2);
            Assert.True(result.DeletedRoamingConfig);
            Assert.False(Directory.Exists(webView));
            Assert.False(Directory.Exists(roamingDir));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void CleanupAfterUninstall_DoesNotTouchUnrelatedLocalInstallFiles()
    {
        var root = CreateTempRoot();
        try
        {
            var local = Path.Combine(root, "Local");
            var roaming = Path.Combine(root, "Roaming");
            var installMarker = Path.Combine(UserDataCleanup.LocalAppDirectory(local), "Latch.exe");
            Directory.CreateDirectory(UserDataCleanup.WebView2Directory(local));
            File.WriteAllText(installMarker, "not-a-real-exe");

            UserDataCleanup.CleanupAfterUninstall(local, roaming);

            Assert.True(File.Exists(installMarker));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateTempRoot()
    {
        var dir = Path.Combine(Path.GetTempPath(), "latch-userdata-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
