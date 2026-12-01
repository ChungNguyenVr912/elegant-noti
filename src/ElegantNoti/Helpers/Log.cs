using System;
using System.IO;

namespace ElegantNoti.Helpers;

/// <summary>Tiny file logger, best effort only.</summary>
public static class Log
{
    private static readonly object Gate = new();

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var file = new FileInfo(AppPaths.LogPath);
                if (file.Exists && file.Length > 1_000_000) file.Delete();
                File.AppendAllText(AppPaths.LogPath,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never crash the app.
        }
    }

    public static void Write(Exception ex, string context) => Write($"[{context}] {ex}");
}
