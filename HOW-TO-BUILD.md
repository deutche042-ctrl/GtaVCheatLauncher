# GTA V Cheat Launcher 1.4.0 — source

A tiny .NET Framework 4.8 WPF + WinForms app (single **~170 KB** exe, no runtime bundled,
no DLLs beside it). The exe is **both the app and its installer**: run it from anywhere
outside the install folder to install, or install it to
`%LocalAppData%\Programs\GTA V Cheat Launcher`.

Why .NET Framework 4.8: every Windows 10/11 machine already has it, so the download drops
from ~72 MB (self-contained .NET 8) to ~0.2 MB with zero runtime install.

## Requirements

* .NET 8 SDK (only to build — the released exe needs nothing but Windows 10/11)
* `Microsoft.NETFramework.ReferenceAssemblies` NuGet package (restored automatically)

## Build

```bash
cd app/GtaVCheatLauncher
dotnet build -c Release
```

Output: `bin/Release/net48/GtaVCheatLauncher.exe` (~174 KB).

Or run `build.bat` on Windows.

## Release (GitHub Actions)

Pushing a tag `v<version>` (for example `v1.4.0`) runs the **Release Windows Installer**
workflow. It validates that the tag matches `<Version>` in `GtaVCheatLauncher.csproj`, builds
the net48 exe, packages it as `GTAV-Cheat-Launcher-Setup-<version>.exe` with a `.sha256`
file, uploads both as a workflow artifact, and publishes them to a GitHub Release.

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
GtaVCheatLauncher.csproj        net48, WPF + WinForms, version 1.4.0
app.manifest                    requireAdministrator, per-monitor-v2 DPI, long paths
App.xaml(.cs)                   mode dispatch (app / install / uninstall), single instance, crash logging
MainWindow.xaml(.cs)            redesigned glass cheat menu (search, categories, settings, animations)
TimerHudWindow.xaml(.cs)        dynamic-island countdown HUD pill with state colors and pulse animation
Models/                         AppSettings, CheatItem
Services/
  CheatDatabaseService.cs       cheats.json database + "All" priority order
  JsonStore.cs                  DataContract JSON helper (no third-party package)
  GlobalHotkeyService.cs        simple low-level Insert hook (proven 1.2.0 design)
  InputService.cs               SendInput scan-code typing, game window detection, foreground
  KeyboardLayoutService.cs      safe per-window en-US switch via WM_INPUTLANGCHANGEREQUEST
  SoundService.cs               synthesized WAV ticks (no audio files)
  SettingsService.cs            settings.json persistence
  TrayIconService.cs            tray icon + context menu
  CrashLog.cs                   %LocalAppData%\GTA V Cheat Launcher\error.log
Setup/
  Installer.cs                  install/uninstall, shortcuts (IShellLink), registry
  SetupWindow.xaml(.cs)         the installer UI
Assets/app.ico                  app + tray icon
```

## 1.4.0 highlights

* **Arabic keyboard fix without freezes.** GTA V translates scan codes through its thread's
  keyboard layout, so an Arabic layout produced gibberish (`//-`). The launcher now switches
  *only GTA V's window thread* to en-US with `WM_INPUTLANGCHANGEREQUEST` + a bounded
  `SendMessageTimeout`, then restores the player's layout. It never injects Alt+Shift /
  Win+Space and never attaches its input queue to the game — the causes of the 1.3.x freezes
  were removed.
* **Proven 1.2.0 input and hotkey path restored.** Simple scan-code typing (one SendInput per
  key, 10 ms gaps), the original foreground helper, and the simple Insert hook.
* **Redesigned menu and dynamic-island HUD** with glass surfaces, accent glow, toggle
  switches, row descriptions, key hints and a pulsing state orb.
* **~99% smaller**: 174 KB exe on .NET Framework 4.8 instead of a 72 MB self-contained
  .NET 8 single file.

## Data files

`cheats.json` and `settings.json` are created next to the exe (portable) or next to the
installed exe (installer). Settings from 1.3.x are migrated automatically (unknown keys are
ignored).

## Notes

* Story Mode only; the game must run in **Windowed Borderless** for the overlay to be visible.
* The manifest requests administrator approval so `SendInput` and the Insert hook work when
  GTA V is elevated. Expect a UAC prompt on launch and on setup.
* While a cheat is typed, only GTA V's thread is on en-US; your Windows layout and other apps
  are untouched, and the previous layout is restored even if typing fails part-way. Toggle
  **Fix Arabic keyboard while typing** in the menu settings if you want to manage it yourself.
