using System;
using BetterNoti.Helpers;
using Microsoft.Win32;

namespace BetterNoti.Services;

/// <summary>Registers the app under HKCU\...\Run so it starts with Windows.</summary>
public static class AutostartService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "BetterNoti";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) != null;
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
