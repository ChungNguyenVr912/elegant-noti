using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using ElegantNoti.Interop;
using ElegantNoti.Services;
using ElegantNoti.ViewModels;
using ElegantNoti.Views;

namespace ElegantNoti;

/// <summary>
/// Owns the main/compact windows and all window-level state:
/// visibility, compact mode, always-on-top, opacity and click-through.
/// </summary>
public sealed class ShellController
{
    private const double ShadowMargin = 10;

    private readonly SettingsService _settings;
    private readonly HistoryStore _store;
    private readonly CompanySessionService _session;
    private readonly CompanyConfigService _companyConfig;
    private SettingsWindow? _settingsWindow;
    private LoginWindow? _loginWindow;

    public MainViewModel ViewModel { get; }
    public MainWindow Main { get; }
    public CompactWindow Compact { get; }
    public CompactToastWindow Toast { get; }
    public TrayService? Tray { get; set; }
    public AttendanceService? Attendance { get; set; }
    public bool IsExiting { get; private set; }

    /// <summary>Raised whenever topmost / compact / click-through changes.</summary>
    public event Action? StateChanged;

    public ShellController(SettingsService settings, MainViewModel vm, HistoryStore store,
        CompanySessionService session, CompanyConfigService companyConfig)
    {
        _settings = settings;
        _store = store;
        _session = session;
        _companyConfig = companyConfig;
        ViewModel = vm;
        Main = new MainWindow(vm, this);
        Compact = new CompactWindow(vm, this);
        Toast = new CompactToastWindow { Anchor = Compact };

        Toast.Clicked += n =>
        {
            ViewModel.MarkRead(n);
            SetCompact(false);
        };
        Compact.LocationChanged += (_, _) =>
        {
            if (Toast.IsVisible) Toast.Reposition();
        };
        vm.NewArrived += OnNewArrived;
    }

    /// <summary>Arrival feedback: glowing border beam (both modes) + drop-down toast in compact mode.</summary>
    private void OnNewArrived(NotificationViewModel n)
    {
        double seconds = Math.Clamp(_settings.Current.GlowSeconds, 1, 30);

        if (!IsCompact)
        {
            Main.Celebrate(seconds); // no-op when hidden
            return;
        }
        if (!Compact.IsVisible) return;

        Compact.Celebrate(seconds);
        if (_settings.Current.CompactToastEnabled)
            Toast.ShowNotification(n, Math.Clamp(_settings.Current.CompactToastSeconds, 1, 15));
    }

    public bool AlwaysOnTop => _settings.Current.AlwaysOnTop;
    public bool IsCompact => _settings.Current.CompactMode;
    public bool ClickThrough => _settings.Current.ClickThrough;

    private Window ActiveWindow => IsCompact ? Compact : Main;

    public void Initialize(bool startHidden)
    {
        RestorePlacement();

        foreach (var w in new Window[] { Main, Compact, Toast })
        {
            w.Topmost = AlwaysOnTop;
            new WindowInteropHelper(w).EnsureHandle();
        }
        ApplyOpacity();
        Toast.Topmost = true; // a toast should always be seen
        NativeMethods.SetToolWindow(new WindowInteropHelper(Compact).Handle);
        ApplyClickThrough();

        if (!startHidden) ShowActive();
    }

    public void ShowActive()
    {
        var w = ActiveWindow;
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        WindowDragger.EnsureOnScreen(w); // saved position may be off-screen (e.g. monitor/DPI change)
        w.Activate();
    }

    public void HideAll()
    {
        SavePlacement();
        Toast.HideNow();
        Main.Hide();
        Compact.Hide();
    }

    public void ToggleVisibility()
    {
        if (ActiveWindow.IsVisible && ActiveWindow.WindowState != WindowState.Minimized) HideAll();
        else ShowActive();
    }

    public void SetCompact(bool compact)
    {
        SavePlacement();
        _settings.Current.CompactMode = compact;
        _settings.Save();
        Toast.HideNow();

        // Open the other mode exactly where the current window is.
        Window from = compact ? Main : Compact;
        Window to = compact ? Compact : Main;
        if (from.IsVisible) WindowDragger.PlaceInPlaceOf(to, from);

        from.Hide();
        ShowActive();
        StateChanged?.Invoke();
    }

    public void SetTopmost(bool on)
    {
        _settings.Current.AlwaysOnTop = on;
        Main.Topmost = on;
        Compact.Topmost = on;
        if (_settingsWindow != null) _settingsWindow.Topmost = on;

        // Click-through without topmost would leave an unreachable window behind others.
        if (!on && ClickThrough)
        {
            _settings.Current.ClickThrough = false;
            ApplyClickThrough();
        }

        _settings.Save();
        StateChanged?.Invoke();
    }

    public bool OpacityBackgroundOnly => _settings.Current.OpacityBackgroundOnly;

    /// <summary>Lowest allowed opacity: content stays readable when only the background fades.</summary>
    public double OpacityMinimum => OpacityBackgroundOnly ? 0.1 : 0.3;

    public void SetOpacity(double value, bool persist)
    {
        _settings.Current.Opacity = value;
        ApplyOpacity();
        if (persist) _settings.Save();
    }

    public void SetOpacityBackgroundOnly(bool on)
    {
        _settings.Current.OpacityBackgroundOnly = on;
        ApplyOpacity();
        _settings.Save();
    }

    /// <summary>
    /// Whole-window mode fades the windows themselves; background-only mode keeps windows
    /// opaque and fades only the surface brushes (see App.ApplySurfaceOpacity).
    /// </summary>
    private void ApplyOpacity()
    {
        double value = Math.Clamp(double.IsNaN(_settings.Current.Opacity) ? 1 : _settings.Current.Opacity,
            OpacityMinimum, 1.0);
        _settings.Current.Opacity = value;

        double windowOpacity = OpacityBackgroundOnly ? 1 : value;
        foreach (var w in new Window[] { Main, Compact, Toast })
            w.Opacity = windowOpacity;

        App.Current.ApplySurfaceOpacity(OpacityBackgroundOnly ? value : 1);
    }

    public void SetClickThrough(bool on)
    {
        if (on && !AlwaysOnTop)
        {
            _settings.Current.AlwaysOnTop = true;
            Main.Topmost = Compact.Topmost = true;
        }

        _settings.Current.ClickThrough = on;
        _settings.Save();
        ApplyClickThrough();
        StateChanged?.Invoke();

        if (on)
            Tray?.ShowHint("Đã bật xuyên chuột", "Nhấn Ctrl+Alt+N hoặc dùng menu khay hệ thống để tắt.");
    }

    private void ApplyClickThrough()
    {
        foreach (var w in new Window[] { Main, Compact, Toast })
            NativeMethods.SetClickThrough(new WindowInteropHelper(w).Handle, ClickThrough);
    }

    /// <summary>Ctrl+Alt+N: first escape click-through, otherwise toggle visibility.</summary>
    public void OnHotkey()
    {
        if (ClickThrough)
        {
            SetClickThrough(false);
            ShowActive();
        }
        else
        {
            ToggleVisibility();
        }
    }

    public void OpenSettings()
    {
        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }

        var vm = new SettingsViewModel(_settings, _store, _session, _companyConfig, Attendance!, this);
        _settingsWindow = new SettingsWindow(vm) { Topmost = AlwaysOnTop };
        _settingsWindow.Closed += (_, _) =>
        {
            vm.Commit();
            vm.Detach();
            _settingsWindow = null;
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    /// <summary>
    /// Opens (or focuses) the embedded-browser login window at company.json's loginEndpoint.
    /// Returns an error message when the config is missing or incomplete.
    /// </summary>
    public string? OpenLogin()
    {
        if (_loginWindow != null)
        {
            _loginWindow.Activate();
            return null;
        }

        var config = _companyConfig.Load(out var error);
        if (config == null) return error;
        if (config.LoginUri is not { } site) return "company.json thiếu \"domain\" hoặc \"loginEndpoint\" hợp lệ.";

        var window = new LoginWindow(_session, site) { Topmost = AlwaysOnTop };
        _loginWindow = window;
        window.Closed += async (_, _) =>
        {
            _loginWindow = null;
            if (!window.Saved) return;
            await CheckCompanyLoginAsync(); // fetch the employee info right away
            if (Attendance != null) await Attendance.CheckAsync(remind: false);
        };
        window.Show();
        window.Activate();
        return null;
    }

    /// <summary>Runs check-login against company.json; Error with a message when the config is unusable.</summary>
    public async Task<(LoginState State, string Detail)> CheckCompanyLoginAsync()
    {
        var config = _companyConfig.Load(out var error);
        if (config == null) return (LoginState.Error, error ?? "");
        if (config.CheckLoginUri is not { } uri)
            return (LoginState.Error, "company.json thiếu \"checkLoginEndpoint\" hợp lệ.");
        return await _session.CheckLoginAsync(uri);
    }

    public void CloseLogin() => _loginWindow?.Close();

    public void Exit()
    {
        IsExiting = true;
        SavePlacement();
        _settings.Save();
        _settingsWindow?.Close();
        _loginWindow?.Close();
        Application.Current.Shutdown();
    }

    private void RestorePlacement()
    {
        var s = _settings.Current;
        var work = SystemParameters.WorkArea;

        if (s.MainWidth is > 200 && s.MainHeight is > 200)
        {
            Main.Width = s.MainWidth.Value;
            Main.Height = s.MainHeight.Value;
        }
        // Saved positions are used as-is; ShowActive() pulls them back inside the nearest
        // monitor's work area, so an off-screen position keeps its side instead of resetting.
        // Defaults sit flush against the right edge (windows have a 10px transparent shadow margin).
        Main.Left = s.MainLeft ?? work.Right - Main.Width + ShadowMargin;
        Main.Top = s.MainTop ?? work.Top + 8;

        Compact.Left = s.CompactLeft ?? work.Right - Compact.Width + ShadowMargin;
        Compact.Top = s.CompactTop ?? work.Bottom - Compact.Height - 8;
    }

    private void SavePlacement()
    {
        var s = _settings.Current;
        if (Main.WindowState == WindowState.Normal && Main.IsLoaded)
        {
            s.MainLeft = Main.Left;
            s.MainTop = Main.Top;
            s.MainWidth = Main.Width;
            s.MainHeight = Main.Height;
        }
        if (Compact.IsLoaded)
        {
            s.CompactLeft = Compact.Left;
            s.CompactTop = Compact.Top;
        }
    }

}
