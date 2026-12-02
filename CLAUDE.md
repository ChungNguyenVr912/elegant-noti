# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

ElegantNoti: a C# .NET 8 WPF tray app (Windows only) that mirrors Windows toast notifications into its own panel, stores history in SQLite, and can stay on top / go compact / click-through. Single project: `src/ElegantNoti`. UI strings are Vietnamese; code and comments are English.

## Commands

The repo lives on a Windows drive and is often edited from WSL; build with the Windows SDK (`dotnet.exe` from WSL, or PowerShell).

```powershell
dotnet build src/ElegantNoti                 # build
dotnet run --project src/ElegantNoti         # run (add -- --minimized to start hidden in tray)
./scripts/publish.ps1                        # self-contained single-file exe -> publish/
./scripts/publish.ps1 -FrameworkDependent    # needs .NET Desktop Runtime 8+ -> publish-lite/
./scripts/publish.ps1 -Dll                   # no exe: publish-dll/ElegantNoti.cmd runs dotnet.exe app\ElegantNoti.dll
./scripts/send-test-toast.ps1 -Title "Hello" -Body "Test body"   # fire a real toast to test the listener
./scripts/make-icon.ps1                      # regenerate Assets/app.ico
```

There are no automated tests and no linter; verify by running the app and sending test toasts. The app is single-instance: close the running copy (tray → exit) before `dotnet run`/build, or the second launch just activates the first and exits (and the exe is locked).

## Architecture

- **`App.xaml.cs`** is the composition root (no DI container). It creates services in order: `SettingsService` → `HistoryStore` → `MainViewModel` → `ShellController` + `TrayService` → `HotkeyService` → `NotificationListenerService`. It also owns single-instance (named mutex + `Local\ElegantNoti.Activate` event) and **all theming**.
- **Theming**: `Themes/Dark.xaml` / `Light.xaml` are swapped into `Resources.MergedDictionaries[0]` (`Styles.xaml` is index 1). Custom background, accent and "background-only" opacity are applied by writing frozen brushes to the *top level* of `Application.Resources` (keys `WindowBg`, `CardBg`, `CardHoverBg`, `InputBg`, `Accent`, `AccentSoft`, `AccentText`), which override the merged theme; removing the keys reverts to the theme. Always reference these brushes with `DynamicResource`. Light/dark text palette is chosen by luminance of the custom background.
- **`ShellController`** owns every window (`MainWindow`, `CompactWindow`, `CompactToastWindow`, `SettingsWindow`) and window-level state: visibility, compact mode, topmost, opacity, click-through, placement save/restore. Window state changes go through it, not through the windows directly. Invariant: click-through forces always-on-top (and turning topmost off turns click-through off); Ctrl+Alt+N first escapes click-through, otherwise toggles visibility.
- **`NotificationListenerService`** uses WinRT `UserNotificationListener`. Unpackaged apps can't subscribe to `NotificationChanged`, so it **polls every 1.5 s** on a background thread and diffs by key `"{appId}|{id}|{creationTimeMs}"`. New records are inserted via `HistoryStore.TryInsert` (dedup) and raised on a background thread; `App` marshals them to the dispatcher into `MainViewModel.AddIncoming`. App icons are extracted via `Interop/ShellIcon` and cached as PNGs (`AppPaths.IconFileFor`).
- **`HistoryStore`**: raw `Microsoft.Data.Sqlite` (no ORM); deletes are soft (`deleted = 1`); retention purge runs at startup.
- **`SettingsService`**: `AppSettings` serialized as JSON. Per-app rules (`AppRules`: hidden / muted-until) live in settings; hidden apps are still recorded but never shown or counted. `RulesChanged` notifies the view model.
- MVVM via `CommunityToolkit.Mvvm`. `MainViewModel` holds the list, filters, unread count (which drives tray icon, title and compact window via `App.OnUnreadChanged`).
- Win32 interop (click-through, tool window, hotkey, dragging, keeping windows on-screen) is in `Interop/`.

## Gotchas

- `ImplicitUsings` is disabled and both `UseWPF` and `UseWindowsForms` are on (WinForms only for the tray `NotifyIcon`): add explicit `using`s and qualify ambiguous types (`System.Windows` vs `System.Windows.Forms`, e.g. `Application`, `Color`).
- Data lives in `%LOCALAPPDATA%\ElegantNoti\` (`history.db`, `settings.json`, `log.txt`, `icons/`); `AppPaths` migrates the old `BetterNoti` folder on first run. Errors go to `log.txt` via `Helpers/Log`.
- The dev machine's app control blocks unsigned exes, so the app is run as `dotnet ElegantNoti.dll` (`publish.ps1 -Dll`). Keep that path working: `App.OnStartup` calls `FreeConsole()` to drop dotnet.exe's console, and `AutostartService` registers `dotnet.exe "<dll>"` when hosted by dotnet.
- App metadata (Company, Authors, Copyright, Description, Version) is set in `ElegantNoti.csproj` and read at runtime by `Helpers/AppInfo.cs` (Settings → Giới thiệu).
- Notification access must be allowed in Windows Settings › Privacy & security › Notifications; the app re-checks every 3 s until granted.
