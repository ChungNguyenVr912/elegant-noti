using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using BetterNoti.Helpers;
using BetterNoti.Services;
using BetterNoti.ViewModels;
using Microsoft.Win32;
using Windows.UI.Notifications.Management;

namespace BetterNoti;

public partial class App : Application
{
    private const string MutexName = @"Local\BetterNoti.SingleInstance";
    private const string ActivateEventName = @"Local\BetterNoti.Activate";

    private Mutex? _mutex;
    private EventWaitHandle? _activateEvent;
    private SettingsService? _settings;
    private HistoryStore? _store;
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
        ApplyTheme(_settings.Current.Theme);
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _store = new HistoryStore(AppPaths.DbPath);
        _store.Purge(_settings.Current.RetentionDays);

        _vm = new MainViewModel(_store, _settings);
        _vm.Load();

        _shell = new ShellController(_settings, _vm, _store);
        _tray = new TrayService(_shell);
        _shell.Tray = _tray;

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
        };
        _clock.Start();

        _listener = new NotificationListenerService(_store);
        _listener.NotificationArrived += record => Dispatcher.InvokeAsync(() => _vm.AddIncoming(record));
        await StartListenerAsync();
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
        _shell?.Main.SetUnreadOverlay(count);
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General && _settings?.Current.Theme == "System")
            Dispatcher.InvokeAsync(() => ApplyTheme("System"));
    }

    public void ApplyTheme(string theme)
    {
        bool dark = theme switch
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
        ApplySurfaceOpacity(_surfaceAlpha); // overrides are built from the theme's brushes
    }

    private static readonly string[] CardSurfaceKeys = { "CardBg", "CardHoverBg", "InputBg" };
    private double _surfaceAlpha = 1;

    /// <summary>
    /// "Background only" transparency: overrides the theme's surface brushes at the top level
    /// of Application.Resources (which wins over merged dictionaries) with alpha-reduced copies,
    /// so text and icons stay opaque. <paramref name="alpha"/> &gt;= 1 restores the theme brushes.
    /// </summary>
    public void ApplySurfaceOpacity(double alpha)
    {
        _surfaceAlpha = Math.Clamp(alpha, 0, 1);
        var theme = Resources.MergedDictionaries[0];

        if (_surfaceAlpha >= 1)
        {
            Resources.Remove("WindowBg");
            foreach (var key in CardSurfaceKeys) Resources.Remove(key);
            return;
        }

        // Every window paints WindowBg twice (shadow layer + content layer); use a per-layer
        // alpha whose two stacked layers add up to the requested alpha: 1 - (1 - x)^2 = a.
        double windowFactor = 1 - Math.Sqrt(1 - _surfaceAlpha);
        // Cards / inputs stay a bit more opaque so their text remains readable.
        double cardFactor = _surfaceAlpha + (1 - _surfaceAlpha) * 0.4;

        SetFaded("WindowBg", windowFactor);
        foreach (var key in CardSurfaceKeys) SetFaded(key, cardFactor);

        void SetFaded(string key, double factor)
        {
            if (theme[key] is not SolidColorBrush brush) return;
            var c = brush.Color;
            var faded = new SolidColorBrush(Color.FromArgb((byte)Math.Round(c.A * factor), c.R, c.G, c.B));
            faded.Freeze();
            Resources[key] = faded;
        }
    }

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
