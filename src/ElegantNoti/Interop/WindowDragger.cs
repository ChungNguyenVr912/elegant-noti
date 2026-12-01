using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ElegantNoti.Interop;

/// <summary>
/// Moves a window by dragging <c>dragArea</c> without the system move loop (DragMove),
/// so Windows never offers Aero Snap / Snap Layouts or maximizes the window.
/// Adds magnetic snapping to the left/right edges of the monitor work area, compensating
/// the transparent shadow margin so the visible card sits flush against the edge.
/// Also disables maximize for the window.
/// </summary>
public static class WindowDragger
{
    public static void Attach(Window window, UIElement dragArea, double shadowMarginDip = 10, double thresholdDip = 20)
    {
        bool dragging = false;
        NativeMethods.POINT startCursor = default;
        NativeMethods.RECT startRect = default;

        IntPtr Handle() => new WindowInteropHelper(window).Handle;

        dragArea.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 1) return;
            var hwnd = Handle();
            if (hwnd == IntPtr.Zero ||
                !NativeMethods.GetCursorPos(out startCursor) ||
                !NativeMethods.GetWindowRect(hwnd, out startRect))
                return;

            dragging = dragArea.CaptureMouse();
        };

        dragArea.MouseMove += (_, _) =>
        {
            if (!dragging || !NativeMethods.GetCursorPos(out var cursor)) return;

            var desired = new NativeMethods.RECT
            {
                Left = startRect.Left + (cursor.X - startCursor.X),
                Top = startRect.Top + (cursor.Y - startCursor.Y),
            };
            desired.Right = desired.Left + (startRect.Right - startRect.Left);
            desired.Bottom = desired.Top + (startRect.Bottom - startRect.Top);

            Snap(window, ref desired, shadowMarginDip, thresholdDip);
            NativeMethods.SetWindowPos(Handle(), IntPtr.Zero, desired.Left, desired.Top, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        };

        dragArea.MouseLeftButtonUp += (_, _) =>
        {
            if (!dragging) return;
            dragging = false;
            dragArea.ReleaseMouseCapture();
        };

        dragArea.LostMouseCapture += (_, _) => dragging = false;

        // No maximize: strip WS_MAXIMIZEBOX and undo any maximize that slips through.
        if (Handle() != IntPtr.Zero) NativeMethods.RemoveMaximizeBox(Handle());
        else window.SourceInitialized += (_, _) => NativeMethods.RemoveMaximizeBox(Handle());

        window.StateChanged += (_, _) =>
        {
            if (window.WindowState == WindowState.Maximized) window.WindowState = WindowState.Normal;
        };
    }

    private static void Snap(Window window, ref NativeMethods.RECT rect, double marginDip, double thresholdDip)
    {
        var monitor = NativeMethods.MonitorFromRect(ref rect, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info)) return;

        double scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        int margin = (int)Math.Round(marginDip * scale);
        int threshold = (int)Math.Round(thresholdDip * scale);
        var work = info.rcWork;

        int visibleLeft = rect.Left + margin;
        int visibleRight = rect.Right - margin;

        int shift = 0;
        if (Math.Abs(visibleLeft - work.Left) < threshold)
            shift = work.Left - visibleLeft;
        else if (Math.Abs(visibleRight - work.Right) < threshold)
            shift = work.Right - visibleRight;

        rect.Left += shift;
        rect.Right += shift;

        ClampToWork(ref rect, work, margin);
    }

    /// <summary>Keeps the visible part (rect minus shadow margin) fully inside the work area.</summary>
    private static void ClampToWork(ref NativeMethods.RECT rect, NativeMethods.RECT work, int margin)
    {
        int dx = 0, dy = 0;
        if (rect.Right - margin > work.Right) dx = work.Right - (rect.Right - margin);
        if (rect.Left + margin + dx < work.Left) dx = work.Left - (rect.Left + margin); // left wins if too wide
        if (rect.Bottom - margin > work.Bottom) dy = work.Bottom - (rect.Bottom - margin);
        if (rect.Top + margin + dy < work.Top) dy = work.Top - (rect.Top + margin);    // top wins if too tall

        rect.Left += dx;
        rect.Right += dx;
        rect.Top += dy;
        rect.Bottom += dy;
    }

    /// <summary>Work area (in DIPs) of the monitor hosting the given window.</summary>
    public static Rect WorkAreaOf(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (hwnd == IntPtr.Zero || monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info))
            return SystemParameters.WorkArea;

        var dpi = VisualTreeHelper.GetDpi(window);
        var w = info.rcWork;
        return new Rect(w.Left / dpi.DpiScaleX, w.Top / dpi.DpiScaleY,
            (w.Right - w.Left) / dpi.DpiScaleX, (w.Bottom - w.Top) / dpi.DpiScaleY);
    }

    /// <summary>
    /// Places <paramref name="target"/> where <paramref name="source"/> is, anchored to the
    /// source's corner nearest the screen edges (e.g. bottom-right stays bottom-right), so
    /// switching between compact and full mode happens "in place" and grows into the screen.
    /// Both windows share the same shadow margin, so aligning outer edges aligns visible edges.
    /// </summary>
    public static void PlaceInPlaceOf(Window target, Window source)
    {
        double srcW = source.ActualWidth > 0 ? source.ActualWidth : source.Width;
        double srcH = source.ActualHeight > 0 ? source.ActualHeight : source.Height;
        double dstW = target.ActualWidth > 0 ? target.ActualWidth : target.Width;
        double dstH = target.ActualHeight > 0 ? target.ActualHeight : target.Height;

        var work = WorkAreaOf(source);
        bool alignRight = source.Left + srcW / 2 > work.Left + work.Width / 2;
        bool alignBottom = source.Top + srcH / 2 > work.Top + work.Height / 2;

        target.Left = alignRight ? source.Left + srcW - dstW : source.Left;
        target.Top = alignBottom ? source.Top + srcH - dstH : source.Top;
    }

    /// <summary>Moves the window back inside its monitor's work area if it is (partly) off-screen.</summary>
    public static void EnsureOnScreen(Window window, double shadowMarginDip = 10)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out var rect)) return;

        var monitor = NativeMethods.MonitorFromRect(ref rect, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info)) return;

        int margin = (int)Math.Round(shadowMarginDip * VisualTreeHelper.GetDpi(window).DpiScaleX);
        var original = rect;
        ClampToWork(ref rect, info.rcWork, margin);
        if (rect.Left == original.Left && rect.Top == original.Top) return;

        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, rect.Left, rect.Top, 0, 0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
    }
}
