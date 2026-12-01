using System;
using ElegantNoti.Helpers;
using Microsoft.Win32;

namespace ElegantNoti.Services;

/// <summary>Registers the app under HKCU\...\Run so it starts with Windows.</summary>
public static class AutostartService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ElegantNoti";
    private const string LegacyValueName = "BetterNoti"; // before the rename

    /// <summary>True if registered under the current or the legacy name (migrated by <see cref="Set"/>).</summary>
    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) != null || key?.GetValue(LegacyValueName) != null;
        }
        catch
        {
            return false;
        }
    }

    public static void Set(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            key.DeleteValue(LegacyValueName, throwOnMissingValue: false);
            if (enable)
                key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" --minimized");
            else
                key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            Log.Write(ex, "Autostart");
        }
    }
}
