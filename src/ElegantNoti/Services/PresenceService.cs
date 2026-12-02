using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using ElegantNoti.Helpers;
using ElegantNoti.Interop;
using Microsoft.Win32;

namespace ElegantNoti.Services;

/// <summary>
/// Event-driven "is someone at the PC" state: not locked, display on, not suspended.
/// No polling: Windows notifies session switches, display power and sleep/resume.
/// Create and use on the UI thread; <see cref="ActiveChanged"/> is raised there.
/// </summary>
public sealed class PresenceService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly HwndSource _window;
    private IntPtr _displayNotification;

    public bool IsLocked { get; private set; }
    public bool IsDisplayOn { get; private set; } = true;
    public bool IsSuspended { get; private set; }
    public bool IsActive => !IsLocked && IsDisplayOn && !IsSuspended;

    /// <summary>Raised on the UI thread when <see cref="IsActive"/> flips.</summary>
    public event Action<bool>? ActiveChanged;

    public PresenceService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        IsLocked = IsLockScreenShown();

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        // Message-only window to receive display power notifications.
        _window = new HwndSource(new HwndSourceParameters("ElegantNoti.Presence")
        {
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE
            Width = 0,
            Height = 0,
            WindowStyle = 0,
        });
        _window.AddHook(WndProc);
        var guid = NativeMethods.GUID_CONSOLE_DISPLAY_STATE;
        // Windows sends the current display state right after registering.
        _displayNotification = NativeMethods.RegisterPowerSettingNotification(
            _window.Handle, ref guid, NativeMethods.DEVICE_NOTIFY_WINDOW_HANDLE);

        Log.Write($"Presence: start ({Describe()})");
    }

    private static bool IsLockScreenShown()
    {
        var desktop = NativeMethods.OpenInputDesktop(0, false, NativeMethods.DESKTOP_SWITCHDESKTOP);
        if (desktop == IntPtr.Zero) return true;
        NativeMethods.CloseDesktop(desktop);
        return false;
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        bool? locked = e.Reason switch
        {
            SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect
                or SessionSwitchReason.RemoteDisconnect => true,
            SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect
                or SessionSwitchReason.RemoteConnect => false,
            _ => null,
        };
        if (locked is { } l) _dispatcher.InvokeAsync(() => Update(() => IsLocked = l, e.Reason.ToString()));
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode is not (PowerModes.Suspend or PowerModes.Resume)) return;
        bool suspended = e.Mode == PowerModes.Suspend;
        _dispatcher.InvokeAsync(() => Update(() => IsSuspended = suspended, e.Mode.ToString()));
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_POWERBROADCAST && wParam.ToInt32() == NativeMethods.PBT_POWERSETTINGCHANGE)
        {
            var setting = Marshal.PtrToStructure<NativeMethods.POWERBROADCAST_SETTING>(lParam);
            if (setting.PowerSetting == NativeMethods.GUID_CONSOLE_DISPLAY_STATE)
            {
                bool on = setting.Data != 0; // 1 = on, 2 = dimmed (still on), 0 = off
                Update(() => IsDisplayOn = on, on ? "display on" : "display off");
            }
        }
        return IntPtr.Zero;
    }

    private void Update(Action apply, string reason)
    {
        bool before = IsActive;
        apply();
        if (before == IsActive) return;
        Log.Write($"Presence: {(IsActive ? "active" : "inactive")} ({reason}; {Describe()})");
        ActiveChanged?.Invoke(IsActive);
    }

    private string Describe() =>
        $"locked={IsLocked}, display={(IsDisplayOn ? "on" : "off")}, suspended={IsSuspended}";

    public void Dispose()
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        if (_displayNotification != IntPtr.Zero)
        {
            NativeMethods.UnregisterPowerSettingNotification(_displayNotification);
            _displayNotification = IntPtr.Zero;
        }
        _window.RemoveHook(WndProc);
        _window.Dispose();
    }
}
