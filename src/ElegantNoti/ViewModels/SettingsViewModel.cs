using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows.Media;
using ElegantNoti.Helpers;
using ElegantNoti.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ElegantNoti.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly ShellController _shell;
    private readonly CompanySessionService _session;
    private bool _syncing;

    public ObservableCollection<AppRuleViewModel> Apps { get; } = new();

    /// <summary>Background colour: presets + hex input.</summary>
    public ColorPickerViewModel BackgroundPicker { get; }

    /// <summary>Accent colour (buttons, sliders, toggles, highlights): presets + hex input.</summary>
    public ColorPickerViewModel AccentPicker { get; }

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

    // Company-site session
    [ObservableProperty] private string _companySiteUrl;
    [ObservableProperty] private string _sessionStatus = "";
    [ObservableProperty] private string _sessionCheckText = "";
    [ObservableProperty] private bool _hasSession;

    public SettingsViewModel(SettingsService settings, HistoryStore store, CompanySessionService session, ShellController shell)
    {
        _settings = settings;
        _session = session;
        _shell = shell;
        _companySiteUrl = settings.Current.CompanySiteUrl ?? "";
        RefreshSessionStatus();
        _session.SessionChanged += OnSessionChanged;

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

        BackgroundPicker = new ColorPickerViewModel(new[]
        {
            ((string?)null, "Mặc định (theo theme)"),
            ("#1F2228", "Graphite"), ("#141B2D", "Midnight"), ("#15241D", "Forest"),
            ("#2A1520", "Wine"), ("#2B303B", "Slate"),
            ("#F3EEE4", "Sand"), ("#E6F4EE", "Mint"), ("#E7F0FB", "Sky"), ("#EFEAF8", "Lavender"),
        }, s.BackgroundColor, hex =>
        {
            _settings.Current.BackgroundColor = hex;
            _settings.Save();
            App.Current.SetCustomBackground(App.ParseColor(hex));
        });

        AccentPicker = new ColorPickerViewModel(new[]
        {
            ((string?)null, "Mặc định (theo theme)"),
            ("#3D63F2", "Blue"), ("#8B5CF6", "Violet"), ("#EC4899", "Pink"), ("#F43F5E", "Rose"),
            ("#F97316", "Orange"), ("#F59E0B", "Amber"), ("#22C55E", "Green"), ("#14B8A6", "Teal"),
            ("#64748B", "Slate"),
        }, s.AccentColor, hex =>
        {
            _settings.Current.AccentColor = hex;
            _settings.Save();
            App.Current.SetCustomAccent(App.ParseColor(hex));
        });

        // Apps from history plus apps that only exist in rules (history may have been cleared)
        var apps = store.GetApps();
        foreach (var (appId, appName, iconPath) in apps)
            Apps.Add(new AppRuleViewModel(settings, appId, appName, iconPath));
        foreach (var (appId, rule) in s.AppRules.Where(r => apps.All(a => a.AppId != r.Key)))
            Apps.Add(new AppRuleViewModel(settings, appId, rule.AppName, null));

        shell.StateChanged += SyncFromShell;
    }

    // About section (values come from the assembly metadata defined in the .csproj)
    public string AboutTitle => AppInfo.Product;
    public string AboutVersion => $"Phiên bản {AppInfo.Version}";
    public string AboutDescription => AppInfo.Description;
    public string AboutAuthor => $"Tác giả: {AppInfo.Company}";
    public string AboutCopyright => AppInfo.Copyright;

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

    public void Detach()
    {
        _shell.StateChanged -= SyncFromShell;
        _session.SessionChanged -= OnSessionChanged;
    }

    partial void OnCompanySiteUrlChanged(string value)
    {
        var url = value.Trim();
        _settings.Current.CompanySiteUrl = url.Length == 0 ? null : url;
        _settings.Save();
    }

    /// <summary>The configured company URL, or null (with a hint shown) when it is not a valid http(s) URL.</summary>
    private Uri? GetSiteUri()
    {
        if (Uri.TryCreate(CompanySiteUrl.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            return uri;
        }
        SessionCheckText = "Hãy nhập URL hợp lệ, ví dụ https://portal.congty.vn";
        return null;
    }

    // SessionChanged can come from a background HTTP call.
    private void OnSessionChanged() => App.Current.Dispatcher.InvokeAsync(RefreshSessionStatus);

    private void RefreshSessionStatus()
    {
        var s = _session.Current;
        HasSession = s is { IsComplete: true };
        if (s is not { IsComplete: true })
        {
            SessionStatus = "Chưa đăng nhập.";
            return;
        }

        static string Fmt(DateTimeOffset t) => t.ToLocalTime().ToString("HH:mm dd/MM", CultureInfo.InvariantCulture);
        if (!_session.HasSession)
        {
            SessionStatus = "Phiên đã hết hạn, hãy đăng nhập lại.";
            return;
        }

        var text = $"Đã lưu phiên lúc {Fmt(s.SavedAt)}";
        if (s.UpdatedAt > s.SavedAt) text += $" · cập nhật {Fmt(s.UpdatedAt)}";
        text += s.Expires is { } exp ? $" · hết hạn {Fmt(exp)}" : " · cookie phiên (hết hạn khi server hủy)";
        SessionStatus = text;
    }

    [RelayCommand]
    private void Login()
    {
        if (GetSiteUri() is not { } uri) return;
        SessionCheckText = "";
        _shell.OpenLogin(uri);
    }

    [RelayCommand]
    private async System.Threading.Tasks.Task CheckSession()
    {
        if (GetSiteUri() is not { } uri) return;
        SessionCheckText = "Đang kiểm tra...";
        var (result, detail) = await _session.CheckAsync(uri.AbsoluteUri);
        SessionCheckText = result switch
        {
            SessionCheckResult.Valid => $"Phiên còn hiệu lực ({detail}).",
            SessionCheckResult.Expired => $"Phiên đã hết hạn ({detail}), hãy đăng nhập lại.",
            SessionCheckResult.NoSession => "Chưa có phiên đăng nhập.",
            _ => $"Không kiểm tra được: {detail}",
        };
    }

    [RelayCommand]
    private void Logout()
    {
        _shell.CloseLogin();
        _session.Clear();
        SessionCheckText = "Đã đăng xuất.";
    }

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

/// <summary>
/// Reusable colour choice: a row of preset swatches plus a "#RRGGBB" input.
/// <c>apply(null)</c> means "theme default".
/// </summary>
public sealed partial class ColorPickerViewModel : ObservableObject
{
    private readonly Action<string?> _apply;
    private bool _syncingHex;

    public ColorPickerViewModel(IEnumerable<(string? Hex, string Label)> presets, string? current, Action<string?> apply)
    {
        _apply = apply;
        foreach (var (hex, label) in presets)
            Swatches.Add(new ColorSwatchViewModel(hex, label, SelectCommand));
        _customHex = current ?? "";
        MarkSelected(current);
    }

    public ObservableCollection<ColorSwatchViewModel> Swatches { get; } = new();

    [ObservableProperty] private string _customHex;
    [ObservableProperty] private bool _customHexInvalid;

    [RelayCommand]
    private void Select(string? hex) => Apply(hex, updateText: true);

    partial void OnCustomHexChanged(string value)
    {
        if (_syncingHex) return;
        if (string.IsNullOrWhiteSpace(value))
        {
            CustomHexInvalid = false;
            return;
        }
        var color = App.ParseColor(value);
        CustomHexInvalid = color == null;
        if (color is { } c) Apply($"#{c.R:X2}{c.G:X2}{c.B:X2}", updateText: false);
    }

    private void Apply(string? hex, bool updateText)
    {
        _apply(hex);
        MarkSelected(hex);
        if (!updateText) return;
        _syncingHex = true;
        CustomHex = hex ?? "";
        CustomHexInvalid = false;
        _syncingHex = false;
    }

    private void MarkSelected(string? hex)
    {
        foreach (var s in Swatches)
            s.IsSelected = string.Equals(s.Hex, hex, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed partial class ColorSwatchViewModel : ObservableObject
{
    public ColorSwatchViewModel(string? hex, string label, System.Windows.Input.ICommand select)
    {
        Hex = hex;
        Label = label;
        SelectCommand = select;
        if (App.ParseColor(hex) is { } c)
        {
            var solid = new SolidColorBrush(c);
            solid.Freeze();
            Brush = solid;
        }
        else
        {
            // "Theme default": half light / half dark.
            var split = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Color.FromRgb(0xF4, 0xF5, 0xF8), 0), new GradientStop(Color.FromRgb(0xF4, 0xF5, 0xF8), 0.5),
                new GradientStop(Color.FromRgb(0x1B, 0x1B, 0x21), 0.5), new GradientStop(Color.FromRgb(0x1B, 0x1B, 0x21), 1),
            }, new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));
            split.Freeze();
            Brush = split;
        }
    }

    public string? Hex { get; }
    public string Label { get; }
    public Brush Brush { get; }
    public System.Windows.Input.ICommand SelectCommand { get; }

    [ObservableProperty] private bool _isSelected;
}

public sealed partial class AppRuleViewModel : ObservableObject
{
    private readonly SettingsService _settings;

    public AppRuleViewModel(SettingsService settings, string appId, string appName, string? iconPath)
    {
        _settings = settings;
        AppId = appId;
        AppName = appName;
        Icon = IconCache.Get(iconPath) ?? IconCache.Get(AppPaths.IconFileFor(appId));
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
