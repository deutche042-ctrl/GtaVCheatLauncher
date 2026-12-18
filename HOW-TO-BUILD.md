# GTA V Cheat Launcher 1.3.0 — source

A .NET 8 WPF + WinForms app. The published exe is **both the app and its installer**
(it installs itself to `%LocalAppData%\Programs\GTA V Cheat Launcher`).

## Requirements

* .NET 8 SDK (`dotnet --version` >= 8.0)
* Windows 10 / 11 x64 (to run). It also cross-compiles from Linux/macOS.

## Build

```bash
cd app/GtaVCheatLauncher
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

Output: `bin/Release/net8.0-windows/win-x64/publish/GtaVCheatLauncher.exe` (~68 MB, single file,
no .NET runtime needed on the target machine).

On Linux/macOS add `-p:EnableWindowsTargeting=true`.

Or just run `build.bat` on Windows.

## Run modes

| Start | Behaviour |
| --- | --- |
| The exe from any folder that is not the install dir | shows the setup window |
| `/install` | forces the setup window |
| `/app` | runs the app (no setup) |
| `/uninstall` | removes shortcuts, folder and registry entry |
| The installed copy | runs the app |

## Layout

```
GtaVCheatLauncher.csproj        net8.0-windows, WPF + WinForms, single-file publish
app.manifest                    asInvoker, per-monitor-v2 DPI, long paths
App.xaml(.cs)                   mode dispatch (app / install / uninstall), crash logging
MainWindow.xaml(.cs)            the overlay cheat menu (Insert), search, categories
TimerHudWindow.xaml(.cs)        the click-through countdown pill + auto-renew logic
Models/                         AppSettings, CheatItem
Services/
  CheatDatabaseService.cs       cheats.json database + "All" priority order
  GlobalHotkeyService.cs        low-level Insert hook + polling fallback + menu key capture
  InputService.cs               SendInput: scan-code cheat typing, game focus
  KeyboardLayoutService.cs      switches GTA V's window to en-US before typing
  Win32Input.cs                 shared SendInput scan-code helpers
  SoundService.cs               synthesized WAV ticks (no audio files)
  SettingsService.cs            settings.json persistence
  TrayIconService.cs            tray icon + context menu
  CrashLog.cs                   %LocalAppData%\GTA V Cheat Launcher\error.log
Setup/
  Installer.cs                  install/uninstall, shortcuts (IShellLink), registry
  SetupWindow.xaml(.cs)         the installer UI
Assets/app.ico                  app + tray icon
```

## Data files

`cheats.json` and `settings.json` are created next to the exe (portable) or next to the
installed exe (installer). Edit `cheats.json` to add codes; any entry with
`"durationSeconds"` gets a HUD countdown (used by PAINKILLER auto-renew).

## Notes

* Story Mode only, and the game must run in **Windowed Borderless** for the overlay to be visible.
* If the game runs elevated, run the launcher elevated too (UIPI blocks SendInput otherwise).
* Cheat typing uses hardware scan codes and automatically switches GTA V's window to the en-US layout (toggle "Force English Layout in GTA V" in the menu settings).
* The menu is a non-activating overlay: while it is open, keys are routed to it by the keyboard hook, so GTA V stays in the foreground.
