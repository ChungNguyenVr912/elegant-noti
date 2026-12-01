using System;
using System.Globalization;
using ElegantNoti.Helpers;
using ElegantNoti.Interop;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace ElegantNoti.Services;

/// <summary>System tray icon with an unread-count badge and a context menu.</summary>
public sealed class TrayService : IDisposable
{
    private readonly ShellController _shell;
    private readonly Forms.NotifyIcon _icon;
    private readonly Drawing.Icon _baseIcon;
    private readonly Forms.ToolStripMenuItem _compactItem;
    private readonly Forms.ToolStripMenuItem _topmostItem;
    private readonly Forms.ToolStripMenuItem _clickThroughItem;
    private IntPtr _badgeHandle = IntPtr.Zero;
    private Drawing.Icon? _badgeIcon;

    public TrayService(ShellController shell)
    {
        _shell = shell;
        _baseIcon = LoadBaseIcon();

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Hiện / ẩn cửa sổ", null, (_, _) => _shell.ToggleVisibility());
        _compactItem = new Forms.ToolStripMenuItem("Chế độ thu gọn", null, (_, _) => _shell.SetCompact(!_shell.IsCompact));
        _topmostItem = new Forms.ToolStripMenuItem("Luôn nổi trên cùng", null, (_, _) => _shell.SetTopmost(!_shell.AlwaysOnTop));
        _clickThroughItem = new Forms.ToolStripMenuItem("Xuyên chuột (Ctrl+Alt+N)", null, (_, _) => _shell.SetClickThrough(!_shell.ClickThrough));
        menu.Items.Add(_compactItem);
        menu.Items.Add(_topmostItem);
        menu.Items.Add(_clickThroughItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Đánh dấu tất cả đã đọc", null, (_, _) => _shell.ViewModel.MarkAllRead());
        menu.Items.Add("Cài đặt...", null, (_, _) => _shell.OpenSettings());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Thoát", null, (_, _) => _shell.Exit());
        menu.Opening += (_, _) => SyncChecks();

        _icon = new Forms.NotifyIcon
        {
            Icon = _baseIcon,
            Text = "ElegantNoti",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) _shell.ToggleVisibility();
        };
    }

    private void SyncChecks()
    {
        _compactItem.Checked = _shell.IsCompact;
        _topmostItem.Checked = _shell.AlwaysOnTop;
        _clickThroughItem.Checked = _shell.ClickThrough;
    }

    public void SetUnread(int count)
    {
        _icon.Text = count > 0 ? $"ElegantNoti — {count} chưa đọc" : "ElegantNoti";

        var oldHandle = _badgeHandle;
        var oldIcon = _badgeIcon;

        if (count > 0)
        {
            using var bmp = RenderBadge(count);
            _badgeHandle = bmp.GetHicon();
            _badgeIcon = Drawing.Icon.FromHandle(_badgeHandle);
            _icon.Icon = _badgeIcon;
        }
        else
        {
            _badgeHandle = IntPtr.Zero;
            _badgeIcon = null;
            _icon.Icon = _baseIcon;
        }

        oldIcon?.Dispose();
        if (oldHandle != IntPtr.Zero) NativeMethods.DestroyIcon(oldHandle);
    }

    public void ShowHint(string title, string text) =>
        _icon.ShowBalloonTip(3000, title, text, Forms.ToolTipIcon.Info);

    private Drawing.Bitmap RenderBadge(int count)
    {
        var bmp = new Drawing.Bitmap(32, 32);
        using var g = Drawing.Graphics.FromImage(bmp);
        g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawIcon(_baseIcon, new Drawing.Rectangle(0, 0, 32, 32));

        var text = count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);
        int width = text.Length switch { 1 => 20, 2 => 24, _ => 32 };
        var rect = new Drawing.Rectangle(32 - width, 0, width, 20);

        using (var red = new Drawing.SolidBrush(Drawing.Color.FromArgb(0xFF, 0x4D, 0x6A)))
        using (var path = RoundedRect(rect, 10))
        {
            g.FillPath(red, path);
        }

        using var font = new Drawing.Font("Segoe UI", text.Length > 2 ? 10f : 12f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
        using var format = new Drawing.StringFormat
        {
            Alignment = Drawing.StringAlignment.Center,
            LineAlignment = Drawing.StringAlignment.Center,
        };
        g.DrawString(text, font, Drawing.Brushes.White, new Drawing.RectangleF(rect.X, rect.Y + 1, rect.Width, rect.Height), format);
        return bmp;
    }

    private static Drawing.Drawing2D.GraphicsPath RoundedRect(Drawing.Rectangle r, int radius)
    {
        int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new Drawing.Drawing2D.GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Drawing.Icon LoadBaseIcon()
    {
        try
        {
            var info = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (info != null)
            {
                using var stream = info.Stream;
                return new Drawing.Icon(stream, 32, 32);
            }
        }
        catch (Exception ex)
        {
            Log.Write(ex, "TrayIcon");
        }
        return (Drawing.Icon)Drawing.SystemIcons.Information.Clone();
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _badgeIcon?.Dispose();
        if (_badgeHandle != IntPtr.Zero) NativeMethods.DestroyIcon(_badgeHandle);
        _baseIcon.Dispose();
    }
}
