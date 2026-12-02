using System;
using System.IO;

namespace ElegantNoti.Helpers;

public static class AppPaths
{
    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ElegantNoti");

    public static string IconsDir => Path.Combine(DataDir, "icons");
    public static string DbPath => Path.Combine(DataDir, "history.db");
    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string LogPath => Path.Combine(DataDir, "log.txt");

    /// <summary>Company-site session cookies, DPAPI-encrypted.</summary>
    public static string SessionPath => Path.Combine(DataDir, "session.dat");

    /// <summary>Company website endpoints (domain, login, check-login), edited by hand.</summary>
    public static string CompanyConfigPath => Path.Combine(DataDir, "company.json");

    /// <summary>Browser profile used by the company-site login window.</summary>
    public static string WebViewDataDir => Path.Combine(DataDir, "WebView2");

    /// <summary>Deterministic cached-icon path for an AppUserModelId.</summary>
    public static string IconFileFor(string appId)
    {
        var hash = Convert.ToHexString(
            System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(appId)))[..16];
        return Path.Combine(IconsDir, hash + ".png");
    }

    /// <summary>Data folder used before the app was renamed from BetterNoti.</summary>
    private static string LegacyDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BetterNoti");

    public static void Ensure()
    {
        MigrateLegacyData();
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(IconsDir);
    }

    /// <summary>Moves history/settings/icons from the old BetterNoti folder on first run.</summary>
    private static void MigrateLegacyData()
    {
        try
        {
            if (Directory.Exists(LegacyDataDir) && !Directory.Exists(DataDir))
                Directory.Move(LegacyDataDir, DataDir);
        }
        catch
        {
            // Old folder locked (e.g. old version still running): start fresh, keep the old data.
        }
    }
}
