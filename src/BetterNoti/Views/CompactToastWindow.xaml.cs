using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BetterNoti.Interop;
using BetterNoti.ViewModels;

namespace BetterNoti.Views;

/// <summary>
/// Short-lived toast that drops down from under the compact window when a notification
/// arrives. Auto-hides after a configurable duration; hovering pauses it.
/// </summary>
public partial class CompactToastWindow : Window
{
    private const double ShadowMargin = 10;
    private const double Gap = 6;

    private readonly DispatcherTimer _timer = new();
    private readonly Storyboard _progress = new();
    private TimeSpan _remaining;
    private DateTime _startedAt;
    private bool _above;
    private bool _hiding;

    /// <summary>The compact window the toast attaches to.</summary>
    public Window? Anchor { get; set; }

    /// <summary>Raised when the user clicks the toast.</summary>
    public event Action<NotificationViewModel>? Clicked;

    public CompactToastWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => NativeMethods.SetToolWindow(new WindowInteropHelper(this).Handle);

        _timer.Tick += (_, _) => HideAnimated();

        var bar = new DoubleAnimation(1, 0, Duration.Automatic);
        Storyboard.SetTarget(bar, Progress);
        Storyboard.SetTargetProperty(bar, new PropertyPath("(UIElement.RenderTransform).(ScaleTransform.ScaleX)"));
        _progress.Children.Add(bar);
    }

    public void ShowNotification(NotificationViewModel n, double seconds)
    {
        DataContext = n;
        _hiding = false;
        _remaining = TimeSpan.FromSeconds(Math.Clamp(seconds, 0.5, 60));

        if (!IsVisible) Show();
        UpdateLayout();
        Reposition();
        AnimateIn();

        ((DoubleAnimation)_progress.Children[0]).Duration = new Duration(_remaining);
        _progress.Begin(this, true);
        RestartTimer();
    }

    /// <summary>Places the toast just below (or above, if no room) the anchor window.</summary>
    public void Reposition()
    {
        if (Anchor == null) return;
        double height = ActualHeight > 0 ? ActualHeight : 120;
        double visibleAnchorTop = Anchor.Top + ShadowMargin;
        double visibleAnchorBottom = Anchor.Top + Anchor.ActualHeight - ShadowMargin;

        double belowTop = visibleAnchorBottom + Gap - ShadowMargin;
        var work = WindowDragger.WorkAreaOf(Anchor);
        _above = belowTop + height - ShadowMargin > work.Bottom;

        Left = Anchor.Left;
        Top = _above ? visibleAnchorTop - Gap - height + ShadowMargin : belowTop;
    }

    public void HideNow()
    {
        _timer.Stop();
        _progress.Stop(this);
        _hiding = false;
        Hide();
    }

    private void RestartTimer()
    {
        _timer.Stop();
        _timer.Interval = _remaining;
        _startedAt = DateTime.UtcNow;
        _timer.Start();
    }

    private void AnimateIn()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(220);
        Slide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(_above ? 16 : -16, 0, duration) { EasingFunction = ease });
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration));
    }

    private void HideAnimated()
    {
        _timer.Stop();
        if (!IsVisible) return;
        _hiding = true;

        var duration = TimeSpan.FromMilliseconds(180);
        Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, _above ? 16 : -16, duration));
        var fade = new DoubleAnimation(1, 0, duration);
        fade.Completed += (_, _) =>
        {
            // A new notification may have re-shown the toast meanwhile.
            if (_hiding) HideNow();
        };
        Root.BeginAnimation(OpacityProperty, fade);
    }

    private void Root_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_hiding || !_timer.IsEnabled) return;
        _timer.Stop();
        _remaining -= DateTime.UtcNow - _startedAt;
        if (_remaining < TimeSpan.FromMilliseconds(300)) _remaining = TimeSpan.FromMilliseconds(300);
        _progress.Pause(this);
    }

    private void Root_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_hiding || !IsVisible || _timer.IsEnabled) return;
        _progress.Resume(this);
        RestartTimer();
    }

    private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is NotificationViewModel n) Clicked?.Invoke(n);
        HideNow();
    }
}
