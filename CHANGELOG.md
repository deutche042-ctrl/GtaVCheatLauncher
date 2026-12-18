# GTA V Cheat Launcher 1.4.1 — Dynamic Island HUD + Arabic layout fix

1. **Arabic keyboard typing fixed for real.** 1.4.0 switched only the main window's thread
   (`process.MainWindowHandle`) and verified that one thread — but GTA V's input is not always
   translated on that thread, so the console still received `//..` and `x..` gibberish. Now:
   - the game window is chosen as the **largest visible game window** (class `grcWindow` /
     title `Grand Theft Auto V` / process id), not blindly `MainWindowHandle`;
   - after focusing, the **actual foreground window** of the game process becomes the typing
     target (owned/popup windows included);
   - `WM_INPUTLANGCHANGEREQUEST` is sent to **every window of the game process across all
     threads** (Toolhelp32 thread list + child + message-only windows) and the foreground
     thread's layout is verified with `GetKeyboardLayout`;
   - if it is still non-English, a short shared-queue `ActivateKeyboardLayout` is tried, then
     a silent **Alt+Shift** tap (the player's own hotkey) is sent **once at a time and
     verified after each tap** — never spammed, and stopped immediately if the game loses
     foreground;
   - the previous layout is restored with the same verified path, so Arabic comes back after
     each cheat;
   - detailed diagnostics are written to `error.log` (window class/title/pid, thread count,
     non-English thread count, which method worked).
2. **macOS-style Dynamic Island HUD.** Solid pure-black capsule (no green blob or border
   fill), hairline top highlight, compact V orb, small uppercase cheat name, big white
   monospace timer, subtle accent status dot with pulse, thin 2.5 px progress line, and a
   stretch-open animation. Accent color only tints the dot, progress line and timer when the
   timer is warning (amber) or urgent/failed (red).

# GTA V Cheat Launcher 1.4.0 — tiny, fixed input, redesigned UI

1. **Arabic keyboard gibberish fixed without freezing the game.** GTA V translates hardware
   scan codes through the game thread's keyboard layout, so an Arabic layout produced `//-`
   and other gibberish. `KeyboardLayoutService` now switches *only GTA V's window thread* to
   en-US with `WM_INPUTLANGCHANGEREQUEST` delivered via a bounded `SendMessageTimeout`, then
   restores the player's layout after typing (even on failure). The 1.3.x freeze sources are
   gone: no injected Alt+Shift / Win+Space system hotkeys, no `AttachThreadInput` to the game
   thread, no global key capture and no periodic hook reinstall.
2. **Proven 1.2.0 cheat-typing and hotkey path restored.** One combined `SendInput` per scan
   code (Shift held for letters), 10 ms character gap, original `ForceForeground` helper,
   simple low-level Insert hook that only toggles the menu, and the menu activates normally so
   WPF handles search typing natively. Sends stay serialized and failures report a short HUD
   reason (`CLOSED`, `LOADING`, `NO FOCUS`, `BLOCKED`, …). Game window detection still has the
   `grcWindow` / title fallback for renamed executables and waits briefly during loading.
3. **Redesigned menu.** Glass card with accent glow, V badge with live IN GAME / DESKTOP
   status, animated appearance, search bar with focus state, category pills, cheat rows with
   descriptions + duration/code chips, key-hint footer, toggle-switch settings panel and a
   **Fix Arabic keyboard while typing** setting (on by default).
4. **Redesigned dynamic-island HUD.** Full-pill glass island with V orb, glowing state ring,
   monospace countdown, pulsing status orb, progress bar, amber RENEW and red FAILED states,
   scale/fade entrance, and tinted glow that follows the state.
5. **99% smaller download.** Retargeted from self-contained .NET 8 (71.8 MB) to .NET Framework
   4.8, which ships with Windows 10/11: one **174 KB** exe with no DLLs or runtime download.
   JSON persistence uses the framework `DataContractJsonSerializer` — no third-party package.
6. Updated installer (version 1.4.0, net48-compatible folder picker and file APIs), build and
   release workflows, and docs.

# GTA V Cheat Launcher 1.3.2 — Windows setup build

One self-contained .NET 8 (win-x64) application that is **both the installer and the app**.

```
app/GtaVCheatLauncher/
  Setup/Installer.cs           install / uninstall / shortcut / registry logic
  Setup/SetupWindow.xaml(.cs)  installer UI (path, options, progress)
  app.manifest                 requireAdministrator + per-monitor-v2 DPI
  App.xaml.cs                  mode dispatch: App | Install | Uninstall | UninstallRun
  MainWindow.xaml(.cs)         redesigned non-activating overlay menu
  TimerHudWindow.xaml(.cs)     glass countdown HUD pill
  Services/                    hotkeys, input, layout, sound, tray, settings
.github/workflows/build.yml    CI build + GtaVCheatLauncher.exe artifact
.github/workflows/release.yml  tag-triggered Windows installer release + checksum
```

## Mode selection

| Situation | Mode |
| --- | --- |
| exe path == `InstallLocation\GtaVCheatLauncher.exe` (HKCU) | runs the app |
| any other path (Downloads, …) with no flags | setup UI |
| `/install`, `/app` | forced setup / forced app |
| `/uninstall` (Apps & features) | confirm → relaunch temp copy → delete |
| `/uninstall-run "<dir>"` (temp copy) | silent removal + self-delete |

Install target `%LocalAppData%\Programs\GTA V Cheat Launcher` (per-user; the exe requests
administrator approval via the manifest so input reaches an elevated game).
Registry `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\GTAVCheatLauncher`.

## Build

Local (Windows with .NET 8 SDK):

```bash
cd app/GtaVCheatLauncher
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

CI: pushing to `main` (or running the **Build Windows app** workflow manually) builds the
single-file exe on `windows-latest` and uploads it as the `GtaVCheatLauncher-win-x64` artifact.

Release: pushing a tag `v<version>` (or running **Release Windows Installer** manually) builds
and attaches `GTAV-Cheat-Launcher-Setup-<version>.exe` plus its `.sha256` file to a GitHub Release.

## 1.3.2 — fix FAILED / NOT SENT

1. **GTA V window detection hardened.** Besides process names `GTA5` and `GTA5_Enhanced`, the
   launcher now finds the game by its top-level `grcWindow` class or `Grand Theft Auto V` title.
   This covers renamed executables and unusual launch contexts that left the old process lookup
   returning nothing.
2. **Loading screens handled.** When the game process exists but its main window has not appeared
   yet, the launcher waits up to ~1.8 s for the window instead of failing immediately.
3. **Layout fallback expanded.** `Alt+Shift` and `Win+Space` are both tried when switching GTA V
   to en-US; the player's original layout is restored with the same system hotkey when needed.
4. **Failure HUD tells the truth.** Instead of always showing `NOT SENT`, the HUD shows a short
   reason (`CLOSED`, `LOADING`, `NO FOCUS`, `LAYOUT`, `CONSOLE`, `ERROR`) and `error.log`
   records which stage failed, the detected window handle/title, and the full message.
5. **Diagnostics.** Input attempts now log the cheat code, target window handle/title and whether
   the game process was detected, making the next failure report actionable.

## 1.3.1 — compact UI, working input, custom cheat support, admin elevation

1. **Compact UI restored.** The menu is back to a compact 330x400 panel instead of the oversized
   412x640 redesign, with a cleaner header (status pill, Auto/Sound/Settings/Close), compact search
   bar, category pills, dense cheat rows with duration/code chips, footer, and a compact settings
   popover. The Timer HUD pill is back to a slim 222x54 size instead of 248x76.
2. **Cheat typing works again.** The app now runs as administrator (`requireAdministrator`), so
   Windows UIPI no longer blocks `SendInput` and global Insert when GTA V is elevated. Console
   delay default is 180 ms (150-400 ms in the UI) and key timing was adjusted for game input.
3. **English layout switching is best-effort.** `KeyboardLayoutService` broadcasts the layout
   request to all GTA V thread/window/IME windows as well as the main window, with Alt+Shift
   fallback. If GTA V still refuses the switch, typing continues with scan codes instead of
   aborting and showing `FAILED / NOT SENT`. Foreground loss and UIPI blocks now produce a clear
   error message and log line.
4. **Custom cheat codes in `cheats.json`.** CheatDatabaseService loads `cheats.json` next to
   the exe (built-in defaults are written on first run), so added codes appear in the menu and
   can use durations.
5. **Failure feedback.** The HUD shows `FAILED / NOT SENT` only for real input failures, and
   logs the Win32 error or foreground loss to `error.log`.

## 1.3.0 — redesigned UI, temporary layout switching, reliable input

### UI and HUD

1. **Modern dark glass overlay.** The menu was rebuilt as a 412x640 rounded, shadowed panel
   with a GTA-style green accent, V badge, live **IN GAME / DESKTOP** status pill, textured
   header, search bar with an **AR/EN** layout badge, category pills, cheat cards with
   category-colored badges and duration/code chips, an empty-search state, keycap hints in
   the footer, and a settings popover with custom sliders, toggles and a Reset HUD button.
2. **Timer HUD redesign.** The countdown pill is now a 248x76 glass card with a V badge, cheat
   name, AUTO badge, large monospace countdown, status dot and a thin progress bar hugging
   the bottom edge. Locked mode remains click-through; unlocking lets the player drag it.
3. **Keyboard-friendly search.** Typing, Backspace, Ctrl+A, arrow navigation, Enter, Esc and
   Insert all work through the non-activating hook path on both Arabic and English layouts;
   characters are resolved from physical scan codes rather than the active layout.

### Keyboard layout handling

4. **English/Arabic layout switching now restores the player's layout.** Before typing, GTA V's
   window/thread is switched to en-US so its cheat console receives the scan codes correctly;
   `InputService` then **restores the player's original layout** (for example Arabic) in a
   finally block, even when typing fails half-way. The Windows system layout and other apps
   are never changed. If the switch fails, typing attempts to continue with scan codes and logs
   a warning (1.3.1). Toggleable with **Force English Layout in GTA V** (default on) in the menu settings.

### Reliability fixes

5. **Insert stopped working after GTA V was focused.** The low-level keyboard hook now
   runs on its own message-loop thread (never blocked by the WPF UI thread) and is
   reinstalled every 30 s in case Windows removes it after a timeout. A `GetAsyncKeyState`
   polling watchdog toggles the menu even if the hook fails, while the hook still swallows
   Insert so the game never sees it.
6. **Menu no longer steals focus from GTA V.** `MainWindow` is a `WS_EX_NOACTIVATE`
   (`ShowActivated=False`, `WM_MOUSEACTIVATE = MA_NOACTIVATE`) overlay. While visible, the
   hook captures non-modifier keys and routes them to the menu (typing, arrows, Enter,
   Backspace, Ctrl+A, Esc) so the game keeps foreground and the menu receives input in
   fullscreen Borderless or alt-tabbed states. Modifiers and Alt/Ctrl+Tab still pass through.
7. **Arabic keyboard layout produced gibberish (`..///`).** Before typing, `InputService`
   temporarily switches GTA V's window/thread to en-US via `WM_INPUTLANGCHANGEREQUEST`, then
   thread-input attach + `ActivateKeyboardLayout`, then scoped Alt+Shift verification, without
   changing the user's system layout, and restores the original layout after typing. If the
   switch fails, typing continues best-effort with scan codes (1.3.1). Toggleable with **Force
   English Layout in GTA V** (default on) in the menu.
8. **Reliable cheat typing.** Sends are serialized with a `SemaphoreSlim`; every key is a
   Set-1 scan-code tap held 22 ms with gaps, Shift is held for letters, physical keyboard
   input is blocked while typing, and the game foreground is verified before every key.
   Failures now surface via tray balloon, `error.log`, and a `FAILED / NOT SENT` HUD pill
   instead of silently typing a partial code.
9. **Single instance.** Launching the exe again signals the running instance to open the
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
