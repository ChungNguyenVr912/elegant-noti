using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using ElegantNoti.Helpers;
using ElegantNoti.Interop;
using ElegantNoti.ViewModels;

namespace ElegantNoti.Views;

public partial class MainWindow : Window
{
    private readonly ShellController _shell;

    public MainWindow(MainViewModel vm, ShellController shell)
    {
        InitializeComponent();
        WindowDragger.Attach(this, HeaderBar);
        DataContext = vm;
        _shell = shell;
        _shell.StateChanged += SyncState;
        Loaded += (_, _) => SyncState();
    }

    private void SyncState()
    {
        bool on = _shell.AlwaysOnTop;
        PinButton.IsChecked = on;
        PinButton.Content = on ? "" : ""; // Pinned / Pin
    }

    /// <summary>Arrival feedback in full mode: glowing border beam.</summary>
    public void Celebrate(double seconds)
    {
        if (IsVisible) Glow.Play(seconds);
    }

    /// <summary>The app lives in the tray only (no taskbar button), so the count goes in the title.</summary>
    public void SetUnreadTitle(int count) =>
        Title = count > 0 ? $"({count}) ElegantNoti" : "ElegantNoti";

    private void Pin_Click(object sender, RoutedEventArgs e) => _shell.SetTopmost(PinButton.IsChecked == true);

    private void Compact_Click(object sender, RoutedEventArgs e) => _shell.SetCompact(true);

    private void Settings_Click(object sender, RoutedEventArgs e) => _shell.OpenSettings();

    // No taskbar button: a real minimize would leave the window unreachable, so hide to the tray.
    private void Minimize_Click(object sender, RoutedEventArgs e) => _shell.HideAll();

    private void Close_Click(object sender, RoutedEventArgs e) => _shell.HideAll();

    protected override void OnClosing(CancelEventArgs e)
    {
        // The window lives for the whole app lifetime; closing just hides it to the tray.
        if (!_shell.IsExiting)
        {
            e.Cancel = true;
            _shell.HideAll();
        }
        base.OnClosing(e);
    }
}
