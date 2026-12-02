using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ElegantNoti.Helpers;
using ElegantNoti.Interop;
using ElegantNoti.Models;
using ElegantNoti.Services;
using ElegantNoti.ViewModels;
using Microsoft.Win32;
using Windows.UI.Notifications.Management;

namespace ElegantNoti;

public partial class App : Application
{
    private const string MutexName = @"Local\ElegantNoti.SingleInstance";
    private const string ActivateEventName = @"Local\ElegantNoti.Activate";

    private Mutex? _mutex;
    private EventWaitHandle? _activateEvent;
    private SettingsService? _settings;
    private HistoryStore? _store;
    private CompanySessionService? _session;
    private AttendanceService? _attendance;
    private PresenceService? _presence;
    private DispatcherTimer? _returnTimer;
    private MainViewModel? _vm;
    private ShellController? _shell;
    private TrayService? _tray;
    private HotkeyService? _hotkey;
    private NotificationListenerService? _listener;
    private DispatcherTimer? _clock;
    private DispatcherTimer? _accessTimer;

    public static new App Current => (App)Application.Current;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        NativeMethods.FreeConsole(); // no-op unless started via the dotnet host (publish.ps1 -Dll)

        // Single instance: a second launch just asks the first one to show itself.
        _mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ActivateEventName);
                ev.Set();
            }
            catch
            {
                // First instance may be starting up; nothing else to do.
            }
            _mutex.Dispose();
            _mutex = null;
            Shutdown();
            return;
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        ThreadPool.RegisterWaitForSingleObject(_activateEvent,
            (_, _) => Dispatcher.InvokeAsync(() => _shell?.ShowActive()), null, Timeout.Infinite, false);

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write(args.Exception, "Dispatcher");
            args.Handled = true;
        };

        AppPaths.Ensure();
        _settings = new SettingsService(AppPaths.SettingsPath);
        _customBg = ParseColor(_settings.Current.BackgroundColor);
        _customAccent = ParseColor(_settings.Current.AccentColor);
        ApplyTheme(_settings.Current.Theme);
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _store = new HistoryStore(AppPaths.DbPath);
        _store.Purge(_settings.Current.RetentionDays);

        _vm = new MainViewModel(_store, _settings);
        _vm.Load();

        _session = new CompanySessionService();
        var companyConfig = new CompanyConfigService(_settings);
        _shell = new ShellController(_settings, _vm, _store, _session, companyConfig);
        _tray = new TrayService(_shell);
        _shell.Tray = _tray;

        _attendance = new AttendanceService(_session, companyConfig, _settings);
        _shell.Attendance = _attendance;
        _attendance.Changed += SyncAttendance;
        _attendance.ReminderDue += ShowAttendanceReminder;
        _vm.SkipAttendanceRequested += _attendance.SkipToday;
        _session.SessionChanged += () => Dispatcher.InvokeAsync(SyncHeaderName); // may fire off the UI thread

        // Automatic company API calls pause while the PC is locked, the display is off or it sleeps.
        _presence = new PresenceService(Dispatcher);
        _session.AutomaticCallsAllowed = () => _presence.IsActive;
        _presence.ActiveChanged += OnPresenceChanged;

        _vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.UnreadCount)) OnUnreadChanged();
        };

        _hotkey = new HotkeyService();
        _hotkey.Pressed += _shell.OnHotkey;

        // Keep the autostart entry pointing at the current exe location.
        if (AutostartService.IsEnabled()) AutostartService.Set(true);

        bool startHidden = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        _shell.Initialize(startHidden);
        OnUnreadChanged();

        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _clock.Tick += (_, _) =>
        {
            _vm.RefreshTimes();
            _vm.Recount(); // mute windows may have expired
            SyncAttendance(); // the reminder window opens/closes with the clock
        };
        _clock.Start();

        _ = StartCompanyChecksAsync();

        _listener = new NotificationListenerService(_store);
        _listener.NotificationArrived += record => Dispatcher.InvokeAsync(() => _vm.AddIncoming(record));
        await StartListenerAsync();
    }

    private void SyncHeaderName()
    {
        var name = _session?.State == LoginState.LoggedIn ? _session.CurrentEmployee?.EmpName : null;
        _vm!.HeaderName = string.IsNullOrWhiteSpace(name) ? "ElegantNoti" : name.Trim();
    }

    /// <summary>Mirrors the check-in state into the main/compact window badge and banner.</summary>
    private void SyncAttendance()
    {
        if (_attendance == null || _vm == null) return;
        var state = _attendance.State;
        _vm.AttendanceKnown = state is AttendanceState.CheckedIn or AttendanceState.NotCheckedIn;
        _vm.AttendanceCheckedIn = state == AttendanceState.CheckedIn;
        _vm.AttendanceNeedsAttention = _attendance.NeedsAttention;
        _vm.AttendanceText = _attendance.StatusText;
    }

    /// <summary>Not checked in during the reminder window: card in the panel (glow/toast) + tray balloon.</summary>
    private void ShowAttendanceReminder()
    {
        var now = DateTimeOffset.Now;
        _vm!.ShowReminder(new NotificationRecord
        {
            Key = $"{AttendanceService.ReminderAppId}|{now:yyyyMMddHHmm}",
            AppId = AttendanceService.ReminderAppId,
            AppName = "Nhắc check-in",
            Title = "Bạn chưa check-in hôm nay",
            Body = $"Kiểm tra lúc {now:HH:mm}. Bấm \"Bỏ qua hôm nay\" để tắt nhắc.",
            Timestamp = now,
        });
        if (!_settings!.IsMuted(AttendanceService.ReminderAppId) && !_settings.IsHidden(AttendanceService.ReminderAppId))
            _tray?.ShowHint("Bạn chưa check-in hôm nay", "Đừng quên check-in nhé.");
    }

    /// <summary>Startup: verify the session first, then start check-in polling (requests are serialized anyway).</summary>
    private async Task StartCompanyChecksAsync()
    {
        await CheckCompanyLoginAutoAsync();
        _attendance!.Start();
    }

    /// <summary>Back at the PC (unlock / display on / resume): re-check after a short debounce.</summary>
    private void OnPresenceChanged(bool active)
    {
        if (!active)
        {
            _returnTimer?.Stop();
            return;
        }
        if (_returnTimer == null)
        {
            // Unlock and display-on often arrive together: run the checks once.
            _returnTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _returnTimer.Tick += async (_, _) =>
            {
                _returnTimer.Stop();
                await CheckCompanyLoginAutoAsync();
                await _attendance!.CheckIfDueAsync(ignoreInterval: true);
            };
        }
        _returnTimer.Stop();
        _returnTimer.Start();
    }

    /// <summary>
    /// Verifies the saved company session (skipped while the PC is not in use);
    /// only a previously logged-in user is told when it expired.
    /// </summary>
    private async Task CheckCompanyLoginAutoAsync()
    {
        try
        {
            if (_session!.Current is not { IsComplete: true } || !_session.CanRunAutomatic) return;
            var (state, detail) = await _shell!.CheckCompanyLoginAsync();
            Log.Write($"Auto check-login: {state} {detail}");
            if (state == LoginState.Expired)
            {
                _tray?.ShowHint("Phiên đăng nhập công ty đã hết hạn",
                    "Mở Cài đặt › Tài khoản công ty để đăng nhập lại.");
            }
        }
        catch (Exception ex)
        {
            Log.Write(ex, "StartupCheckLogin");
        }
    }

    private async Task StartListenerAsync()
    {
        var status = await _listener!.RequestAccessAsync();
        Log.Write($"Notification access: {status}");

        if (status == UserNotificationListenerAccessStatus.Allowed)
        {
            _vm!.AccessDenied = false;
            _listener.Start();
            return;
        }

        // Wait for the user to grant access in Windows Settings.
        _vm!.AccessDenied = true;
        _accessTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _accessTimer.Tick += (_, _) =>
        {
            if (_listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed) return;
            _accessTimer.Stop();
            _vm.AccessDenied = false;
            _listener.Start();
        };
        _accessTimer.Start();
    }

    private void OnUnreadChanged()
    {
        int count = _vm?.UnreadCount ?? 0;
        _tray?.SetUnread(count);
        _shell?.Main.SetUnreadTitle(count);
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General && _settings?.Current.Theme == "System")
            Dispatcher.InvokeAsync(() => ApplyTheme("System"));
    }

    public void ApplyTheme(string theme)
    {
        // A custom background picks the text palette by luminance so text stays readable.
        bool dark = _customBg is { } bg
            ? Luminance(bg) < 0.5
            : theme switch
            {
                "Dark" => true,
                "Light" => false,
                _ => SystemUsesDarkTheme(),
            };

        var dict = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Themes/{(dark ? "Dark" : "Light")}.xaml"),
        };
        Resources.MergedDictionaries[0] = dict;
        ApplySurfaces(); // overrides are built from the theme's brushes
        ApplyAccent(dark);
    }

    private static readonly string[] AccentKeys = { "Accent", "AccentSoft", "AccentText" };
    private Color? _customAccent;

    /// <summary>Custom accent colour; <c>null</c> = the theme's accent.</summary>
    public void SetCustomAccent(Color? color)
    {
        _customAccent = color is { } c ? Color.FromRgb(c.R, c.G, c.B) : null;
        ApplyTheme(_settings?.Current.Theme ?? "System");
    }

    /// <summary>
    /// Overrides Accent / AccentSoft / AccentText at the top level of Application.Resources.
    /// AccentText (text on accent fills) is white or near-black depending on the accent's luminance.
    /// </summary>
    private void ApplyAccent(bool darkTheme)
    {
        if (_customAccent is not { } a)
        {
            foreach (var key in AccentKeys) Resources.Remove(key);
            return;
        }

        SetBrush("Accent", a);
        // Same translucency as the theme files: dark 0x29, light 0x1F.
        SetBrush("AccentSoft", Color.FromArgb(darkTheme ? (byte)0x29 : (byte)0x1F, a.R, a.G, a.B));
        SetBrush("AccentText", Luminance(a) > 0.62 ? Color.FromRgb(0x1B, 0x1B, 0x21) : Colors.White);

        void SetBrush(string key, Color c)
        {
            var brush = new SolidColorBrush(c);
            brush.Freeze();
            Resources[key] = brush;
        }
    }

    private static readonly string[] SurfaceKeys = { "WindowBg", "CardBg", "CardHoverBg", "InputBg" };
    private double _surfaceAlpha = 1;
    private Color? _customBg;

    /// <summary>"Background only" transparency (alpha &gt;= 1 = opaque surfaces).</summary>
    public void ApplySurfaceOpacity(double alpha)
    {
        _surfaceAlpha = Math.Clamp(alpha, 0, 1);
        ApplySurfaces();
    }

    /// <summary>Custom background colour; <c>null</c> = the theme's own colours.</summary>
    public void SetCustomBackground(Color? color)
    {
        _customBg = color is { } c ? Color.FromRgb(c.R, c.G, c.B) : null;
        ApplyTheme(_settings?.Current.Theme ?? "System");
    }

    /// <summary>
    /// Overrides the surface brushes at the top level of Application.Resources (which wins
    /// over merged dictionaries) with the custom colour and/or alpha-reduced copies, so text
    /// and icons stay opaque. Without custom colour and transparency, the theme brushes are used.
    /// </summary>
    private void ApplySurfaces()
    {
        if (_customBg == null && _surfaceAlpha >= 1)
        {
            foreach (var key in SurfaceKeys) Resources.Remove(key);
            return;
        }

        var theme = Resources.MergedDictionaries[0];
        var baseColors = new Dictionary<string, Color>();
        if (_customBg is { } b)
        {
            bool dark = Luminance(b) < 0.5;
            baseColors["WindowBg"] = b;
            baseColors["CardBg"] = dark ? Blend(b, Colors.White, 0.07) : Blend(b, Colors.White, 0.6);
            baseColors["CardHoverBg"] = dark ? Blend(b, Colors.White, 0.11) : Blend(b, Colors.White, 0.4);
            baseColors["InputBg"] = dark ? Blend(b, Colors.White, 0.09) : Blend(b, Colors.Black, 0.06);
        }
        else
        {
            foreach (var key in SurfaceKeys)
                if (theme[key] is SolidColorBrush brush) baseColors[key] = brush.Color;
        }

        // Every window paints WindowBg twice (shadow layer + content layer); use a per-layer
        // alpha whose two stacked layers add up to the requested alpha: 1 - (1 - x)^2 = a.
        double windowFactor = 1 - Math.Sqrt(1 - _surfaceAlpha);
        // Cards / inputs stay a bit more opaque so their text remains readable.
        double cardFactor = _surfaceAlpha + (1 - _surfaceAlpha) * 0.4;

        foreach (var (key, c) in baseColors)
        {
            double factor = key == "WindowBg" ? windowFactor : cardFactor;
            var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(c.A * factor), c.R, c.G, c.B));
            brush.Freeze();
            Resources[key] = brush;
        }
    }

    /// <summary>Parses "#RRGGBB"; returns null for empty or invalid input.</summary>
    public static Color? ParseColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        hex = hex.Trim();
        if (!hex.StartsWith('#')) hex = "#" + hex;
        if (hex.Length != 7) return null;
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return null;
        }
    }

    private static double Luminance(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;

    private static Color Blend(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch
        {
            return true;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _clock?.Stop();
        _accessTimer?.Stop();
        _returnTimer?.Stop();
        _attendance?.Stop();
        _presence?.Dispose();
        _listener?.Dispose();
        _hotkey?.Dispose();
        _tray?.Dispose();
        _settings?.Save();
        _store?.Dispose();
        _activateEvent?.Dispose();
        if (_mutex != null)
        {
            _mutex.ReleaseMutex();
            _mutex.Dispose();
        }
        base.OnExit(e);
    }
}
