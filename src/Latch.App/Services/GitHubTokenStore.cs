using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Latch.App.Services;

/// <summary>
/// Stores a GitHub PAT locally, protected with Windows DPAPI (current user).
/// Never write tokens to config.json or source control.
/// </summary>
public sealed class GitHubTokenStore
{
    private readonly string _tokenPath;

    public GitHubTokenStore(string? appDataDirectory = null)
    {
        var dir = appDataDirectory
                  ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Latch");
        Directory.CreateDirectory(dir);
        _tokenPath = Path.Combine(dir, "github-release-token.dat");
    }

    public bool HasToken => File.Exists(_tokenPath);

    public string? Read()
    {
        if (!File.Exists(_tokenPath))
        {
            return null;
        }

        byte[]? plain = null;
        try
        {
            var protectedBytes = File.ReadAllBytes(_tokenPath);
            plain = ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
            var token = Encoding.UTF8.GetString(plain).Trim();
            return string.IsNullOrEmpty(token) ? null : token;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (plain is not null)
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
    }

    public void Save(string token)
    {
        token = token.Trim();
        if (string.IsNullOrEmpty(token))
        {
            Clear();
            return;
        }

        var rawBytes = Encoding.UTF8.GetBytes(token);
        try
        {
            var protectedBytes = ProtectedData.Protect(
                rawBytes,
                optionalEntropy: null,
                DataProtectionScope.CurrentUser);
            var tmpPath = $"{_tokenPath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(tmpPath, protectedBytes);
            File.Move(tmpPath, _tokenPath, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(rawBytes);
        }
    }

    public void Clear()
    {
        if (File.Exists(_tokenPath))
        {
            File.Delete(_tokenPath);
        }
    }
}
