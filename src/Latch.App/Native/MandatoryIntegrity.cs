using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Latch.App.Native;

/// <summary>
/// Marks a file or HKCU key so a medium-integrity process cannot rewrite it
/// while Latch is running elevated (No-Write-Up).
/// </summary>
internal static class MandatoryIntegrity
{
    private const int SeFileObject = 1;
    private const int SeRegistryKey = 4;
    private const int LabelSecurityInformation = 0x00000010;
    private const int UnprotectedSaclSecurityInformation = 0x10000000;
    private const uint SddlRevision1 = 1;
    private const string HighLabel = "S:(ML;;NW;;;HI)";

    public static void TryMarkFileHigh(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        TryMark(path, SeFileObject);
    }

    public static void TryMarkRegistryKeyHigh(RegistryKey key)
    {
        var name = key.Name;
        const string prefix = @"HKEY_CURRENT_USER\";
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        TryMark(@"CURRENT_USER\" + name[prefix.Length..], SeRegistryKey);
    }

    private static void TryMark(string objectName, int objectType)
    {
        var sd = IntPtr.Zero;
        try
        {
            if (!ConvertStringSecurityDescriptorToSecurityDescriptor(
                    HighLabel,
                    SddlRevision1,
                    out sd,
                    IntPtr.Zero))
            {
                return;
            }

            if (!GetSecurityDescriptorSacl(sd, out var present, out var sacl, out _))
            {
                return;
            }

            if (!present || sacl == IntPtr.Zero)
            {
                return;
            }

            _ = SetNamedSecurityInfo(
                objectName,
                objectType,
                LabelSecurityInformation | UnprotectedSaclSecurityInformation,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero,
                sacl);
        }
        catch
        {
            // Best-effort. The digest compare still rejects a changed file.
        }
        finally
        {
            if (sd != IntPtr.Zero)
            {
                LocalFree(sd);
            }
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(
        string stringSecurityDescriptor,
        uint stringSdRevision,
        out IntPtr securityDescriptor,
        IntPtr securityDescriptorSize);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetSecurityDescriptorSacl(
        IntPtr pSecurityDescriptor,
        out bool lpbSaclPresent,
        out IntPtr pSacl,
        out bool lpbSaclDefaulted);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint SetNamedSecurityInfo(
        string pObjectName,
        int objectType,
        int securityInfo,
        IntPtr psidOwner,
        IntPtr psidGroup,
        IntPtr pDacl,
        IntPtr pSacl);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
