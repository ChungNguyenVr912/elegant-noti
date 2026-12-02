# ElegantNoti

A friendlier viewer for Windows notifications (C# .NET 8 WPF). It mirrors every Windows toast into a clean panel, keeps a history, and can stay on top of other windows.

## Features
- Panel listing notifications as cards (app icon, title, body, relative time), search, "unread only" filter, group by app
- Read/unread tracking; unread count shown in the header, the compact window, the tray icon and the taskbar
- Always on top (pin button), compact mini window, adjustable opacity, click-through mode
- Tray icon with menu; option to start with Windows (hidden in tray)
- SQLite history (`%LOCALAPPDATA%\ElegantNoti\history.db`), configurable retention
- Per-app rules: hide, or mute for 1h / 8h
- Global hotkey **Ctrl+Alt+N**: show/hide window (also turns click-through off)
- Dark / light / follow-system theme

## Requirements
- Windows 10 1809+ / Windows 11
- To build: .NET 8 SDK (`winget install Microsoft.DotNet.SDK.8`)

## Build & run
```powershell
dotnet run --project src/ElegantNoti
```

## Publish a single .exe
```powershell
./scripts/publish.ps1                       # self-contained, no runtime needed (~76 MB) -> publish/
./scripts/publish.ps1 -FrameworkDependent   # lite (~28 MB), needs .NET Desktop Runtime 8+ -> publish-lite/
```
The lite build rolls forward to newer major runtimes (e.g. .NET 9). Most of its size is the WinRT projection (`Microsoft.Windows.SDK.NET.dll`).

### If the exe is blocked
On machines whose app control blocks unsigned exes ("blocked by administrator"), publish without an exe and run it through the Microsoft-signed `dotnet.exe` (needs .NET Desktop Runtime 8+):
```powershell
./scripts/publish.ps1 -Dll   # -> publish-dll/ (ElegantNoti.cmd + app/)
```
Copy the whole `publish-dll` folder and start `ElegantNoti.cmd` (or `dotnet app\ElegantNoti.dll`). "Start with Windows" registers `dotnet.exe "...\ElegantNoti.dll"`.

## First run: notification access
The app uses `UserNotificationListener`. If it shows "Chưa có quyền đọc thông báo", open
**Settings › Privacy & security › Notifications** and allow apps to access notifications. The app reconnects automatically.

## Testing
```powershell
./scripts/send-test-toast.ps1 -Title "Hello" -Body "Test body"
```

## Metadata
Author/vendor, copyright, description and version are set in `src/ElegantNoti/ElegantNoti.csproj`
(`Company`, `Authors`, `Copyright`, `Description`, `Version`). They appear in the exe's
Properties → Details and in Settings → Giới thiệu (read at runtime by `Helpers/AppInfo.cs`).

## Notes
- Unpackaged apps cannot subscribe to `NotificationChanged`, so the listener polls every 1.5 s.
- Windows still shows its own toast banners. To keep only ElegantNoti, turn off banners per app in Windows Settings (the notifications still reach Action Center, so ElegantNoti still sees them).
- `scripts/make-icon.ps1` regenerates `Assets/app.ico`.
