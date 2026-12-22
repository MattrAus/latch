using Latch.App.Native;
using Microsoft.Win32;

namespace Latch.App.Services;

/// <summary>
/// SHA-256 of the privileged config section, stored in HKCU and labeled high
/// so a medium-integrity process cannot swap it.
/// </summary>
internal static class PrivilegedConfigSealStore
{
    private const string KeyPath = @"Software\Latch";
    private const string ValueName = "PrivilegedConfigSha256";

    public static bool KeyExists()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: false);
        return key is not null;
    }

    public static byte[]? Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: false);
        return key?.GetValue(ValueName) as byte[];
    }

    public static void Write(byte[] digest)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true);
        key.SetValue(ValueName, digest, RegistryValueKind.Binary);
        MandatoryIntegrity.TryMarkRegistryKeyHigh(key);
    }
}
