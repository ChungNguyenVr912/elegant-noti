using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace ElegantNoti.Views;

/// <summary>
/// Glowing border beam laid over a rounded card: two light streaks on opposite sides
/// run around the border. Built from a blurred halo stroke plus a crisp core stroke,
/// both dashed so that exactly two streaks fit the perimeter; animating the dash offset
/// by half a perimeter per loop makes the motion seamless.
/// </summary>
public sealed class GlowBorder : Grid
{
    private const double StreakFraction = 0.18;  // streak length relative to the perimeter
    private const double HalfLapSeconds = 1.4;   // time for a streak to travel half the border

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(double), typeof(GlowBorder),
        new PropertyMetadata(12.0, (d, _) => ((GlowBorder)d).ApplyRadius()));

    public double CornerRadius
    {
        get => (double)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    private readonly Rectangle _halo = new() { StrokeThickness = 2, Effect = new BlurEffect { Radius = 3 } };
    private readonly Rectangle _core = new() { StrokeThickness = 1 };

    public GlowBorder()
    {
        IsHitTestVisible = false;
        Opacity = 0;
        foreach (var r in new[] { _halo, _core })
        {
            r.StrokeDashCap = PenLineCap.Round;
            Children.Add(r);
        }
        ApplyRadius();
    }

    private void ApplyRadius()
    {
        foreach (var r in new[] { _halo, _core })
            r.RadiusX = r.RadiusY = CornerRadius;
    }

    /// <summary>Runs the beam for <paramref name="seconds"/>, fading in and out.</summary>
    public void Play(double seconds)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        // Taken at play time so the colour follows the current theme.
        var c = (TryFindResource("Badge") as SolidColorBrush)?.Color ?? Color.FromRgb(0xFF, 0x4D, 0x6A);
        _halo.Stroke = new SolidColorBrush(c);
        // Brighter centre line: a touch of white only on dark backgrounds; on light ones
        // the pure colour gives the strongest contrast.
        _core.Stroke = new SolidColorBrush(IsDarkBackground() ? Blend(c, Colors.White, 0.25) : c);

        var total = TimeSpan.FromSeconds(Math.Max(seconds, 1));
        StartBeam(_halo, total);
        StartBeam(_core, total);

        // Fade in, hold, fade out; reverts to the base Opacity=0 afterwards.
        var fade = new DoubleAnimationUsingKeyFrames { Duration = total, FillBehavior = FillBehavior.Stop };
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.2))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(total - TimeSpan.FromSeconds(0.3))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(total)));
        BeginAnimation(OpacityProperty, fade);
    }

    private void StartBeam(Rectangle r, TimeSpan total)
    {
        // The stroke is drawn inside the bounds, centred on a rect inset by half the thickness.
        double t = r.StrokeThickness;
        double w = ActualWidth - t;
        double h = ActualHeight - t;
        double rad = Math.Min(Math.Max(CornerRadius - t / 2, 0), Math.Min(w, h) / 2);
        double perimeter = 2 * (w + h) - 8 * rad + 2 * Math.PI * rad;

        double half = perimeter / 2;
        double streak = perimeter * StreakFraction;

        // Dash lengths are expressed in multiples of the stroke thickness.
        r.StrokeDashArray = new DoubleCollection { streak / t, (half - streak) / t };

        var run = new DoubleAnimation(0, -half / t, TimeSpan.FromSeconds(HalfLapSeconds))
        {
            RepeatBehavior = new RepeatBehavior(total),
            FillBehavior = FillBehavior.Stop,
        };
        r.BeginAnimation(Shape.StrokeDashOffsetProperty, run);
    }

    private bool IsDarkBackground()
    {
        if (TryFindResource("WindowBg") is not SolidColorBrush bg) return true;
        var c = bg.Color;
        return 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 128;
    }

    private static Color Blend(Color a, Color b, double amount) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * amount),
        (byte)(a.G + (b.G - a.G) * amount),
        (byte)(a.B + (b.B - a.B) * amount));
}
