using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows.Media;
using BetterNoti.Helpers;
using BetterNoti.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterNoti.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly ShellController _shell;
    private bool _syncing;

    public ObservableCollection<AppRuleViewModel> Apps { get; } = new();

    [ObservableProperty] private double _opacity;
    [ObservableProperty] private bool _opacityBackgroundOnly;
    [ObservableProperty] private bool _alwaysOnTop;
    [ObservableProperty] private bool _clickThrough;
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private int _retentionDays;
    [ObservableProperty] private string _theme;
    [ObservableProperty] private bool _compactToastEnabled;
    [ObservableProperty] private double _compactToastSeconds;
    [ObservableProperty] private double _glowSeconds;

    public SettingsViewModel(SettingsService settings, HistoryStore store, ShellController shell)
    {
        _settings = settings;
        _shell = shell;

        var s = settings.Current;
        _opacity = s.Opacity;
        _opacityBackgroundOnly = s.OpacityBackgroundOnly;
        _alwaysOnTop = s.AlwaysOnTop;
        _clickThrough = s.ClickThrough;
        _startWithWindows = AutostartService.IsEnabled();
        _retentionDays = s.RetentionDays;
        _theme = s.Theme;
        _compactToastEnabled = s.CompactToastEnabled;
        _compactToastSeconds = s.CompactToastSeconds;
        _glowSeconds = s.GlowSeconds;

        // Apps from history plus apps that only exist in rules (history may have been cleared)
        var apps = store.GetApps();
        foreach (var (appId, appName, iconPath) in apps)
            Apps.Add(new AppRuleViewModel(settings, appId, appName, iconPath));
        foreach (var (appId, rule) in s.AppRules.Where(r => apps.All(a => a.AppId != r.Key)))
            Apps.Add(new AppRuleViewModel(settings, appId, rule.AppName, null));

        shell.StateChanged += SyncFromShell;
    }

    public string OpacityText => $"{Math.Round(Opacity * 100)}%";
    public string RetentionText => $"{RetentionDays} ngày";
    public string GlowText => $"{GlowSeconds.ToString("0.#", CultureInfo.InvariantCulture)} giây";
    public string CompactToastText => $"{CompactToastSeconds.ToString("0.#", CultureInfo.InvariantCulture)} giây";

    partial void OnCompactToastSecondsChanged(double value)
    {
        _settings.Current.CompactToastSeconds = value; // persisted in Commit()
        OnPropertyChanged(nameof(CompactToastText));
    }

    partial void OnCompactToastEnabledChanged(bool value)
    {
        _settings.Current.CompactToastEnabled = value;
        _settings.Save();
    }

    partial void OnGlowSecondsChanged(double value)
    {
        _settings.Current.GlowSeconds = value; // persisted in Commit()
        OnPropertyChanged(nameof(GlowText));
    }

    public bool IsThemeSystem { get => Theme == "System"; set { if (value) Theme = "System"; } }
    public bool IsThemeDark { get => Theme == "Dark"; set { if (value) Theme = "Dark"; } }
    public bool IsThemeLight { get => Theme == "Light"; set { if (value) Theme = "Light"; } }

    private void SyncFromShell()
    {
        _syncing = true;
        AlwaysOnTop = _settings.Current.AlwaysOnTop;
        ClickThrough = _settings.Current.ClickThrough;
        _syncing = false;
    }

    public void Detach() => _shell.StateChanged -= SyncFromShell;

    partial void OnOpacityChanged(double value)
    {
        _shell.SetOpacity(value, persist: false);
        OnPropertyChanged(nameof(OpacityText));
    }

    public bool IsOpacityWhole { get => !OpacityBackgroundOnly; set { if (value) OpacityBackgroundOnly = false; } }
    public bool IsOpacityBackground { get => OpacityBackgroundOnly; set { if (value) OpacityBackgroundOnly = true; } }
    public double OpacityMinimum => _shell.OpacityMinimum;

    partial void OnOpacityBackgroundOnlyChanged(bool value)
    {
        _shell.SetOpacityBackgroundOnly(value);
        OnPropertyChanged(nameof(IsOpacityWhole));
        OnPropertyChanged(nameof(IsOpacityBackground));
        OnPropertyChanged(nameof(OpacityMinimum));
        // Switching to whole-window mode may have raised the value to the new minimum.
        Opacity = _settings.Current.Opacity;
    }

    partial void OnAlwaysOnTopChanged(bool value)
    {
        if (!_syncing) _shell.SetTopmost(value);
    }

    partial void OnClickThroughChanged(bool value)
    {
        if (!_syncing) _shell.SetClickThrough(value);
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        AutostartService.Set(value);
        _settings.Current.StartWithWindows = value;
        _settings.Save();
    }

    partial void OnRetentionDaysChanged(int value)
    {
        _settings.Current.RetentionDays = value;
        OnPropertyChanged(nameof(RetentionText));
    }

    partial void OnThemeChanged(string value)
    {
        _settings.Current.Theme = value;
        _settings.Save();
        App.Current.ApplyTheme(value);
        OnPropertyChanged(nameof(IsThemeSystem));
        OnPropertyChanged(nameof(IsThemeDark));
        OnPropertyChanged(nameof(IsThemeLight));
    }

    /// <summary>Persists values that are applied live but saved lazily (slider drags).</summary>
    public void Commit()
    {
        _settings.Current.Opacity = Opacity;
        _settings.Current.RetentionDays = RetentionDays;
        _settings.Current.GlowSeconds = GlowSeconds;
        _settings.Current.CompactToastSeconds = CompactToastSeconds;
        _settings.Save();
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo(AppPaths.DataDir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Write(ex, "OpenDataFolder");
        }
    }
}

public sealed partial class AppRuleViewModel : ObservableObject
{
    private readonly SettingsService _settings;

    public AppRuleViewModel(SettingsService settings, string appId, string appName, string? iconPath)
    {
        _settings = settings;
        AppId = appId;
        AppName = appName;
        Icon = IconCache.Get(iconPath ?? AppPaths.IconFileFor(appId));
        _hidden = settings.IsHidden(appId);
    }

    public string AppId { get; }
    public string AppName { get; }
    public ImageSource? Icon { get; }
    public Brush AvatarBrush => Avatar.BrushFor(AppId);
    public string Initial => Avatar.InitialOf(AppName);

    public bool IsMuted => _settings.IsMuted(AppId);

    public string MuteStatus
    {
        get
        {
            if (!IsMuted) return "";
            var until = _settings.Current.AppRules[AppId].MutedUntil!.Value.ToLocalTime();
            return $"Tắt tiếng đến {until.ToString("HH:mm dd/MM", CultureInfo.InvariantCulture)}";
        }
    }

    [ObservableProperty] private bool _hidden;

    partial void OnHiddenChanged(bool value)
    {
        _settings.GetOrCreateRule(AppId, AppName).Hidden = value;
        _settings.NotifyRulesChanged();
    }

    [RelayCommand]
    private void Mute(string? hours)
    {
        if (!int.TryParse(hours, out var h)) h = 1;
        _settings.GetOrCreateRule(AppId, AppName).MutedUntil = DateTimeOffset.Now.AddHours(h);
        _settings.NotifyRulesChanged();
        RaiseMuteChanged();
    }

    [RelayCommand]
    private void Unmute()
    {
        _settings.GetOrCreateRule(AppId, AppName).MutedUntil = null;
        _settings.NotifyRulesChanged();
        RaiseMuteChanged();
    }

    private void RaiseMuteChanged()
    {
        OnPropertyChanged(nameof(IsMuted));
        OnPropertyChanged(nameof(MuteStatus));
    }
}
