using System;
using System.IO;
using System.Text.Json;
using ElegantNoti.Helpers;
using ElegantNoti.Models;

namespace ElegantNoti.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string _path;

    public AppSettings Current { get; }

    /// <summary>Raised when per-app rules change (hide / mute).</summary>
    public event Action? RulesChanged;

    public SettingsService(string path)
    {
        _path = path;
        Current = Load();
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Options) ?? new AppSettings();
        }
        catch (Exception ex)
        {
            Log.Write(ex, "LoadSettings");
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Options));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Write(ex, "SaveSettings");
        }
    }

    public AppRule GetOrCreateRule(string appId, string appName)
    {
        if (!Current.AppRules.TryGetValue(appId, out var rule))
        {
            rule = new AppRule { AppName = appName };
            Current.AppRules[appId] = rule;
        }
        return rule;
    }

    public bool IsHidden(string appId) =>
        Current.AppRules.TryGetValue(appId, out var r) && r.Hidden;

    public bool IsMuted(string appId) =>
        Current.AppRules.TryGetValue(appId, out var r) && r.MutedUntil is { } until && until > DateTimeOffset.Now;

    public void NotifyRulesChanged()
    {
        Save();
        RulesChanged?.Invoke();
    }
}
