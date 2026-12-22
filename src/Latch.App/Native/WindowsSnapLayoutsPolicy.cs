using Microsoft.Win32;

namespace Latch.App.Native;

/// <summary>
/// Keeps Windows 11's maximize-button Snap Layouts flyout from covering Latch's zone picker.
/// Maps to Settings → System → Multitasking → "Show snap layouts when I hover over a window's maximize button"
/// (<c>HKCU\...\Explorer\Advanced\EnableSnapAssistFlyout</c>).
/// </summary>
public static class WindowsSnapLayoutsPolicy
{
    private const string AdvancedKeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private const string EnableSnapAssistFlyout = "EnableSnapAssistFlyout";

    /// <summary>
    /// When Latch's maximize zone picker is on, disable the native flyout so only Latch shows.
    /// When Latch's picker is off, restore the Windows default (enabled).
    /// </summary>
    public static void SyncWithLatchMaximizeZonePicker(bool latchPickerEnabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(AdvancedKeyPath, writable: true);
            if (key is null)
            {
                return;
            }

            // 0 = hide Windows snap layouts on maximize hover; 1 = show (Windows default).
            key.SetValue(
                EnableSnapAssistFlyout,
                latchPickerEnabled ? 0 : 1,
                RegistryValueKind.DWord);
        }
        catch
        {
            // Best-effort: preference still works; user can toggle Multitasking manually.
        }
    }
}
