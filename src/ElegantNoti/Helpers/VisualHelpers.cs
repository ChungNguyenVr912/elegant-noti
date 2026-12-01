using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ElegantNoti.Helpers;

public static class TimeFormat
{
    private static readonly CultureInfo Vi = new("vi-VN");

    public static string Relative(DateTimeOffset timestamp)
    {
        var local = timestamp.ToLocalTime();
        var now = DateTimeOffset.Now;
        var diff = now - local;

        if (diff.TotalMinutes < 1) return "vừa xong";
        if (diff.TotalMinutes < 60) return $"{(int)diff.TotalMinutes} phút trước";
        if (local.Date == now.Date) return $"{(int)diff.TotalHours} giờ trước";
        if (local.Date == now.Date.AddDays(-1)) return $"Hôm qua {local:HH:mm}";
        if (local.Year == now.Year) return local.ToString("dd/MM HH:mm", Vi);
        return local.ToString("dd/MM/yyyy", Vi);
    }

    public static string Full(DateTimeOffset timestamp) =>
        timestamp.ToLocalTime().ToString("dddd, dd/MM/yyyy HH:mm:ss", Vi);
}

public static class Avatar
{
    private static readonly Color[] Palette =
    {
        Color.FromRgb(0x5B, 0x8D, 0xEF), Color.FromRgb(0x8E, 0x6C, 0xEF), Color.FromRgb(0xE0, 0x6C, 0x9F),
        Color.FromRgb(0xEF, 0x8A, 0x5B), Color.FromRgb(0x3F, 0xB9, 0x8C), Color.FromRgb(0x2F, 0xA8, 0xC9),
        Color.FromRgb(0xD9, 0xA4, 0x2B), Color.FromRgb(0x7A, 0x86, 0x9A),
    };

    private static readonly Dictionary<string, SolidColorBrush> Cache = new();

    public static Brush BrushFor(string key)
    {
        if (Cache.TryGetValue(key, out var cached)) return cached;

        // FNV-1a: stable across runs, unlike string.GetHashCode
        uint hash = 2166136261;
        foreach (var ch in key) hash = (hash ^ ch) * 16777619;

        var brush = new SolidColorBrush(Palette[hash % (uint)Palette.Length]);
        brush.Freeze();
        Cache[key] = brush;
        return brush;
    }

    public static string InitialOf(string name) =>
        string.IsNullOrWhiteSpace(name) ? "?" : name.Trim().Substring(0, 1).ToUpperInvariant();
}

public static class IconCache
{
    private static readonly Dictionary<string, ImageSource?> Cache = new();

    public static ImageSource? Get(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (Cache.TryGetValue(path, out var cached)) return cached;

        ImageSource? image = null;
        try
        {
            if (File.Exists(path))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(path);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 64;
                bmp.EndInit();
                bmp.Freeze();
                image = bmp;
            }
        }
        catch (Exception ex)
        {
            Log.Write(ex, "IconCache");
        }

        // Only cache hits: the icon file may be written later by the listener.
        if (image != null) Cache[path] = image;
        return image;
    }
}

/// <summary>Renders the red unread-count badge used for the taskbar overlay.</summary>
public static class BadgeRenderer
{
    public static ImageSource Create(int count)
    {
        var text = count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);
        double fontSize = text.Length switch { 1 => 20, 2 => 16, _ => 12 };

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0x4D, 0x6A)), null, new Point(16, 16), 16, 16);
            var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                fontSize, Brushes.White, 1.0);
            dc.DrawText(ft, new Point(16 - ft.Width / 2, 16 - ft.Height / 2));
        }

        var rtb = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }
}
