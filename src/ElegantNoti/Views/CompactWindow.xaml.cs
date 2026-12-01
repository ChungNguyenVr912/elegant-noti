using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ElegantNoti.Interop;
using ElegantNoti.ViewModels;

namespace ElegantNoti.Views;

public partial class CompactWindow : Window
{
    private readonly ShellController _shell;

    public CompactWindow(MainViewModel vm, ShellController shell)
    {
        InitializeComponent();
        WindowDragger.Attach(this, Body);
        DataContext = vm;
        _shell = shell;
    }

    /// <summary>Arrival feedback: badge pop + glowing border beam.</summary>
    public void Celebrate(double seconds)
    {
        if (!IsVisible) return;
        Pulse();
        Glow.Play(seconds);
    }

    /// <summary>Small "pop" animation on the badge.</summary>
    private void Pulse()
    {
        var anim = new DoubleAnimation(1.25, 1.0, TimeSpan.FromMilliseconds(450))
        {
            EasingFunction = new ElasticEase { Oscillations = 1, Springiness = 4, EasingMode = EasingMode.EaseOut },
        };
        BadgeScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        BadgeScale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    private void Body_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Dragging is handled by WindowDragger; double-click expands to the full list.
        if (e.ClickCount == 2) _shell.SetCompact(false);
    }

    private void Expand_Click(object sender, RoutedEventArgs e) => _shell.SetCompact(false);

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_shell.IsExiting)
        {
            e.Cancel = true;
            _shell.HideAll();
        }
        base.OnClosing(e);
    }
}
