using System;
using System.Windows.Input;
using System.Windows.Interop;
using ElegantNoti.Interop;

namespace ElegantNoti.Services;

/// <summary>Global hotkey Ctrl+Alt+N, received through a hidden message-only window.</summary>
public sealed class HotkeyService : IDisposable
{
    private const int HotkeyId = 0xB17;
    private readonly HwndSource _source;

    public event Action? Pressed;
    public bool IsRegistered { get; }

    public HotkeyService()
    {
        var parameters = new HwndSourceParameters("ElegantNotiHotkeySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);

        IsRegistered = NativeMethods.RegisterHotKey(
            _source.Handle, HotkeyId,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT,
            (uint)KeyInterop.VirtualKeyFromKey(Key.N));
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            Pressed?.Invoke();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (IsRegistered) NativeMethods.UnregisterHotKey(_source.Handle, HotkeyId);
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
