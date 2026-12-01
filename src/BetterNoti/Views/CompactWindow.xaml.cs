using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BetterNoti.Interop;
using BetterNoti.ViewModels;

namespace BetterNoti.Views;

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

    /// <summary>Arrival feedback: badge pop + left-to-right wave across the card.</summary>
    public void Celebrate(double seconds)
    {
        if (!IsVisible) return;
        Pulse();
        Wave(seconds);
    }

    private const int Crests = 2;              // crests visible at the same time
    private const double CardSweepSeconds = 0.8; // time for a crest to cross the whole card

    /// <summary>
    /// A train of crests moving left → right. The band is a gradient repeating every
    /// <c>period</c> px; shifting it by exactly one period per loop makes the motion seamless.
    /// </summary>
    private void Wave(double seconds)
    {
        double cardWidth = CardLayer.ActualWidth;
        if (cardWidth <= 0) return;
        double period = cardWidth / Crests;

        WaveBand.Width = cardWidth + period;
        WaveBand.Height = CardLayer.ActualHeight;

        // Built per run so the colour follows the current theme.
        var color = (TryFindResource("Badge") as SolidColorBrush)?.Color ?? Color.FromRgb(0xFF, 0x4D, 0x6A);
        WaveBand.Fill = new LinearGradientBrush(new GradientStopCollection
        {
            new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 0),
            new GradientStop(Color.FromArgb(90, color.R, color.G, color.B), 0.5),
            new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1),
        }, new Point(0, 0), new Point(period, 0))
        {
            MappingMode = BrushMappingMode.Absolute,
            SpreadMethod = GradientSpreadMethod.Repeat,
        };

        var total = TimeSpan.FromSeconds(Math.Max(seconds, 1));
        var loop = TimeSpan.FromSeconds(CardSweepSeconds / Crests); // same crest speed as before
        var shift = new DoubleAnimation(-period, 0, loop)
        {
            RepeatBehavior = new RepeatBehavior(total),
            FillBehavior = FillBehavior.Stop,
        };

        // Fade in, hold, fade out; reverts to the base Opacity=0 afterwards.
        var fade = new DoubleAnimationUsingKeyFrames { Duration = total, FillBehavior = FillBehavior.Stop };
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.2))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(total - TimeSpan.FromSeconds(0.3))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(total)));

        WaveShift.BeginAnimation(TranslateTransform.XProperty, shift);
        WaveBand.BeginAnimation(OpacityProperty, fade);
    }

    private void CardLayer_SizeChanged(object sender, SizeChangedEventArgs e) =>
        CardLayer.Clip = new RectangleGeometry(new Rect(e.NewSize), 15, 15);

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
