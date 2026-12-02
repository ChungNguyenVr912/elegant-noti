using System;
using System.IO;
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
                key.SetValue(ValueName, $"{LaunchCommand()} --minimized");
            else
                key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            Log.Write(ex, "Autostart");
        }
    }

    /// <summary>The exe, or <c>"dotnet.exe" "ElegantNoti.dll"</c> when hosted by dotnet (publish.ps1 -Dll).</summary>
    private static string LaunchCommand()
    {
        string exe = Environment.ProcessPath ?? "";
        if (!Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            return $"\"{exe}\"";
        string dll = Path.Combine(AppContext.BaseDirectory, "ElegantNoti.dll");
        return $"\"{exe}\" \"{dll}\"";
    }
}
