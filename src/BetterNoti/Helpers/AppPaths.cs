using System;
using System.IO;

namespace BetterNoti.Helpers;

public static class AppPaths
{
    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BetterNoti");

    public static string IconsDir => Path.Combine(DataDir, "icons");
    public static string DbPath => Path.Combine(DataDir, "history.db");
    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string LogPath => Path.Combine(DataDir, "log.txt");

    /// <summary>Deterministic cached-icon path for an AppUserModelId.</summary>
    public static string IconFileFor(string appId)
    {
        var hash = Convert.ToHexString(
            System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(appId)))[..16];
        return Path.Combine(IconsDir, hash + ".png");
    }

    public static void Ensure()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(IconsDir);
    }
}
