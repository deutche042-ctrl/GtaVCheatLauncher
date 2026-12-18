# GTA V Cheat Launcher 1.3.0 — Windows setup build

One downloadable exe that is **both the installer and the app** (71.8 MB, self-contained .NET 8,
win-x64). Built from the user's updated `GtaVCheatLauncher.zip`.

```
app/GtaVCheatLauncher/         updated source from the zip (unchanged app code)
  Setup/Installer.cs           install / uninstall / shortcut / registry logic
  Setup/SetupWindow.xaml(.cs)  installer UI (path, options, progress)
  app.manifest                 asInvoker + per-monitor-v2 DPI
  App.xaml.cs                  mode dispatch: App | Install | Uninstall | UninstallRun
download/
  GTA-V-Cheat-Launcher-Setup-1.1.0.exe
  index.html
```

## Mode selection

| Situation | Mode |
| --- | --- |
| exe path == `InstallLocation\GtaVCheatLauncher.exe` (HKCU) | runs the app |
| any other path (Downloads, …) with no flags | setup UI |
| `/install`, `/app` | forced setup / forced app |
| `/uninstall` (Apps & features) | confirm → relaunch temp copy → delete |
| `/uninstall-run "<dir>"` (temp copy) | silent removal + self-delete |

Install target `%LocalAppData%\Programs\GTA V Cheat Launcher` (per-user, no UAC).
Registry `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\GTAVCheatLauncher`.

## Build

```bash
export PATH=/vercel/sandbox/.dotnet:$PATH
cd app/GtaVCheatLauncher
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true \
  -p:EnableWindowsTargeting=true
```

## 1.3.0 — Insert hotkey, non-activating menu, Arabic layout fix

1. **Insert stopped working after GTA V was focused.** The low-level keyboard hook now
   runs on its own message-loop thread (never blocked by the WPF UI thread) and is
   reinstalled every 30 s in case Windows removes it after a timeout. A `GetAsyncKeyState`
   polling watchdog toggles the menu even if the hook fails, while the hook still swallows
   Insert so the game never sees it.
2. **Menu no longer steals focus from GTA V.** `MainWindow` is a `WS_EX_NOACTIVATE`
   (`ShowActivated=False`, `WM_MOUSEACTIVATE = MA_NOACTIVATE`) overlay. While visible, the
   hook captures non-modifier keys and routes them to the menu (typing, arrows, Enter,
   Backspace, Ctrl+A, Esc) so the game keeps foreground and the menu receives input in
   fullscreen Borderless or alt-tabbed states. Modifiers and Alt/Ctrl+Tab still pass through.
3. **Arabic keyboard layout produced gibberish (`..///`).** Before typing, `InputService`
   forces GTA V's window/thread to en-US via `WM_INPUTLANGCHANGEREQUEST`, then thread-input
   attach + `ActivateKeyboardLayout`, then scoped Alt+Shift verification, without changing
   the user's system layout. If the switch fails, nothing is typed and the UI shows a clear
   error. Toggleable with **Force English Layout in GTA V** (default on) in the menu.
4. **Reliable cheat typing.** Sends are serialized with a `SemaphoreSlim`; every key is a
   Set-1 scan-code tap held 22 ms with gaps, Shift is held for letters, physical keyboard
   input is blocked while typing, and the game foreground is verified before every key.
   Failures now surface via tray balloon, `error.log`, and a `FAILED / NOT SENT` HUD pill
   instead of silently typing a partial code.
5. **Single instance.** Launching the exe again signals the running instance to open the
   menu via a named activation event, and the mutex is only released by its owner.

## 1.2.0 — auto-renew timing, ordering, feedback

1. **Countdown ran ~3-4 s ahead of the game, so auto-renew cancelled the cheat.** The HUD
   counted `DispatcherTimer` ticks (drift) and re-sent the code the instant its own clock hit
   zero, while GTA V still had the effect running — re-entering PAINKILLER toggles
   invincibility OFF. Now the countdown is computed from a wall clock (`_endsAtUtc`) and a
   **Renew Grace** window (default 5 s, 1-15 s, adjustable in the menu settings) is waited out
   before anything is re-sent. The pill shows `RENEW n` during the grace and amber highlight.
2. **"All" now lists the cheats people actually use first** — `CheatDatabaseService.PriorityOrder`
   ranks invincibility → health → weapons → ability → ammo mods → movement → wanted level →
   world, with everything else (vehicles) keeping database order.
3. **Confirmation for non-timed cheats**: a 1.8 s `SENT <CODE>` pill, so a cheat with no
   countdown still gives visual feedback (was: a beep only).
4. Fixed v1.1.1 leftovers: HUD now hides after any fade-out, `Process` handles disposed.

## Bugs found and fixed in 1.1.1

1. **Menu closed the instant it opened.** The Insert used to open the menu was forwarded to
   every window (`CallNextHookEx`). Because `ShowMenu()` moves the foreground to the menu
   *inside* the hook callback, that same key-down was then delivered to the just-opened
   menu, whose `PreviewKeyDown` maps Insert to "close". Fixed twice over: the hook now
   swallows Insert entirely, and the window ignores Insert for 400 ms after opening.
2. **Insert died after a few presses.** The handler ran `Show()`/`Activate()` inside the
   low-level hook callback; Windows removes hooks that exceed `LowLevelHooksTimeout`
   (300 ms). The hotkey now posts with `Dispatcher.BeginInvoke`.
3. **Cheat codes never typed into GTA V.** `KEYEVENTF_UNICODE` arrives as `VK_PACKET`,
   which the game's input layer ignores. Typing now uses Set-1 hardware scan codes with
   Shift for letters; digits, spaces and Enter included. Default console delay 45 → 110 ms,
   10 ms between characters.
4. **Auto-renew could switch invincibility OFF.** The renewal was sent at exactly 300 s
   while the effect could still be live (our timer starts before the game applies the
   code). A 1500 ms safety buffer now precedes every renewal.
5. **Foreground was not guaranteed.** `SetForegroundWindow` from a background process is
   refused by Windows; typing could land in the wrong window. Now uses
   `AttachThreadInput` + `BringWindowToTop`.
6. **Invisible click-blocker.** The HUD only hid itself after fading out when locked; when
   unlocked the transparent pill stayed on screen and swallowed desktop clicks.
7. **Settings popover fired cheats.** Enter activated a cheat while the settings panel was
   open; Enter is ignored there and Escape closes the panel first.
8. **Crashes were silent** (no window, no trace). Added `DispatcherUnhandledException` /
   `AppDomain` handlers writing `%LocalAppData%\GTA V Cheat Launcher\error.log`, a failing
   tray icon no longer aborts startup, and leaked `Process` handles from the 5-minute
   auto-renew loop are disposed.
