# GTA V Cheat Launcher 1.3.2 — source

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

## Release installer (GitHub Actions)

Pushing a tag `v<version>` (for example `v1.3.2`) runs the **Release Windows Installer**
workflow. It validates that the tag matches `<Version>` in `GtaVCheatLauncher.csproj`, builds the
self-contained single-file exe, packages it as `GTAV-Cheat-Launcher-Setup-<version>.exe`
with a matching `.sha256` file, uploads both as a workflow artifact, and publishes them to a
GitHub Release. The same workflow can be run manually with **workflow_dispatch** and a version
that matches the csproj.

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
app.manifest                    requireAdministrator, per-monitor-v2 DPI, long paths
App.xaml(.cs)                   mode dispatch (app / install / uninstall), crash logging
MainWindow.xaml(.cs)            the compact 330x400 glass overlay cheat menu, search, categories, settings
TimerHudWindow.xaml(.cs)        the slim 222x54 click-through countdown pill + auto-renew logic
Models/                         AppSettings, CheatItem
Services/
  CheatDatabaseService.cs       cheats.json database + "All" priority order
  GlobalHotkeyService.cs        low-level Insert hook + polling fallback + menu key capture
  InputService.cs               SendInput: scan-code cheat typing, game focus, layout restore
  KeyboardLayoutService.cs      temporarily switches GTA V to en-US, then restores the old layout
  KeyLayoutMapper.cs            maps physical scan codes to search characters (AR/EN safe)
  Win32Input.cs                 shared SendInput scan-code / virtual-key helpers
  SoundService.cs               synthesized WAV ticks (no audio files)
  SettingsService.cs            settings.json persistence
  TrayIconService.cs            tray icon + context menu
  CrashLog.cs                   %LocalAppData%\GTA V Cheat Launcher\error.log
Setup/
  Installer.cs                  install/uninstall, shortcuts (IShellLink), registry
  SetupWindow.xaml(.cs)         the installer UI
Assets/app.ico                  app + tray icon
```

## 1.3.2 highlights

* More reliable GTA V detection: standard (`GTA5`), Enhanced (`GTA5_Enhanced`) and renamed or
  unusual launchers through the `grcWindow` class / `Grand Theft Auto V` title fallback.
* If the game is still on a loading screen, the launcher waits briefly for its main window
  instead of failing immediately with `NOT SENT`.
* Keyboard layout fallback now tries both `Alt+Shift` and `Win+Space`, and restores your
  layout with the same hotkey when needed.
* HUD failure messages show the real reason (`CLOSED`, `LOADING`, `NO FOCUS`, `LAYOUT`,
  `CONSOLE`, `ERROR`); the full message is also written to `error.log`.
* Compact 330x400 menu and 222x54 Timer HUD (close to the original 1.2.0 proportions, with the
  cleaner styling kept).

## Data files

`cheats.json` and `settings.json` are created next to the exe (portable) or next to the
installed exe (installer). Edit `cheats.json` to add codes; any entry with
`"durationSeconds"` gets a HUD countdown (used by PAINKILLER auto-renew).

## Notes

* Story Mode only, and the game must run in **Windowed Borderless** for the overlay to be visible.
* The app's manifest requests administrator approval (`requireAdministrator`), so Windows UIPI allows `SendInput` and the Insert hotkey to work with GTA V. Expect a UAC prompt on launch and on setup.
* Cheat typing uses hardware scan codes. Before typing, the launcher temporarily switches GTA V's window/thread to the en-US layout, then restores your original layout (for example Arabic) even if typing fails part-way. Your Windows system layout and other apps are unchanged. Toggle "Force English Layout in GTA V" in the menu settings if you prefer to manage it yourself; if the switch is refused, typing continues best-effort with scan codes and logs a warning.
* The menu is a non-activating overlay: while it is open, keys are routed to it by the keyboard hook, so GTA V stays in the foreground. Search, navigation and hotkeys resolve physical scan codes, so they work on Arabic and English layouts alike.
* The overlay and Timer HUD use the dark glass design; the HUD can be unlocked from the settings popover and dragged anywhere.
