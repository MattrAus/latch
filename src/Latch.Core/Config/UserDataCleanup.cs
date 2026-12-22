namespace Latch.Core.Config;

public sealed record UserDataCleanupResult(
    bool DeletedWebView2,
    bool DeletedRoamingConfig,
    IReadOnlyList<string> Errors);

/// <summary>
/// Paths and cleanup for Latch user data. Velopack uninstall may delete WebView2 cache;
/// roaming <c>config.json</c> is kept unless the user explicitly asks for a purge.
/// Auto-update must never call <see cref="PurgeUserData"/>.
/// </summary>
public static class UserDataCleanup
{
    public const string AppFolderName = "Latch";
    public const string WebView2FolderName = "WebView2";
    public const string ConfigFileName = "config.json";

    public static string LocalAppDirectory(string localAppData) =>
        Path.Combine(RequirePath(localAppData, nameof(localAppData)), AppFolderName);

    public static string WebView2Directory(string localAppData) =>
        Path.Combine(LocalAppDirectory(localAppData), WebView2FolderName);

    public static string RoamingAppDirectory(string roamingAppData) =>
        Path.Combine(RequirePath(roamingAppData, nameof(roamingAppData)), AppFolderName);

    public static string ConfigPath(string roamingAppData) =>
        Path.Combine(RoamingAppDirectory(roamingAppData), ConfigFileName);

    /// <summary>
    /// Velopack <c>--veloapp-uninstall</c> cleanup. Removes WebView2 cache under
    /// <c>%LocalAppData%\Latch\WebView2</c> and leaves <c>%AppData%\Latch</c> in place.
    /// </summary>
    public static UserDataCleanupResult CleanupAfterUninstall(string localAppData, string roamingAppData)
    {
        var errors = new List<string>();
        var webViewDir = WebView2Directory(localAppData);
        var deletedWebView = TryDeleteDirectory(webViewDir, errors);

        // Touch roaming path only to prove it is left intact for tests and callers.
        _ = RoamingAppDirectory(roamingAppData);

        return new UserDataCleanupResult(deletedWebView, DeletedRoamingConfig: false, errors);
    }

    /// <summary>
    /// Explicit user purge after uninstall. Deletes WebView2 cache and roaming settings.
    /// Never call this from Velopack update callbacks.
    /// </summary>
    public static UserDataCleanupResult PurgeUserData(string localAppData, string roamingAppData)
    {
        var errors = new List<string>();
        var deletedWebView = TryDeleteDirectory(WebView2Directory(localAppData), errors);
        var deletedRoaming = TryDeleteDirectory(RoamingAppDirectory(roamingAppData), errors);
        return new UserDataCleanupResult(deletedWebView, deletedRoaming, errors);
    }

    private static bool TryDeleteDirectory(string path, List<string> errors)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return false;
            }

            Directory.Delete(path, recursive: true);
            return true;
        }
        catch (Exception ex)
        {
            errors.Add($"{path}: {ex.Message}");
            return false;
        }
    }

    private static string RequirePath(string path, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, paramName);
        return path;
    }
}
