# GTA V Cheat Launcher (.NET Framework 4.8 WPF)

Lightweight, external, mod-free GTA V PC Story Mode cheat launcher with a compact glass menu
and a dynamic-island countdown HUD. One ~174 KB exe, no runtime download (uses the .NET
Framework 4.8 preinstalled on Windows 10/11). Works with Arabic and English keyboards.

## Build

Requires the .NET 8 SDK. Run `build.bat` or:

```cmd
dotnet build -c Release
```

Output: `bin\Release\net48\GtaVCheatLauncher.exe`.

## Usage Notes

1. **Windowed Borderless**: set Display Mode to **Windowed Borderless** in GTA V graphics so
   the overlay menu and HUD stay visible above the game.
2. **Administrator**: the manifest requests admin approval so `SendInput` and the Insert
   hotkey work when GTA V is elevated.
3. **Controls**:
   - Press **`Insert`** to toggle the cheat menu.
   - Type to search, **`Up`/`Down`** to select, **`Enter`** to activate, **`Esc`/`Insert`** to
     close. The menu forces its own window to en-US so the search box accepts English input.
   - Category pills: All / Player / Wanted / Weapons / Vehicles / World. Settings popover:
     console delay, renew grace, auto-renew, HUD lock, Arabic-keyboard fix, Reset HUD.
   - Activating **`PAINKILLER`** (or any cheat with `"durationSeconds"` in `cheats.json`)
     starts the click-through dynamic-island HUD pill (`05:00` countdown, amber/red states,
     chime on expiration).
4. **Arabic keyboard**: GTA V alone is switched to US English while a cheat is typed, then
   your layout (for example Arabic) is restored — even on failure. No system hotkeys and no
   input-queue attachment, so the game stays responsive. Toggle **Fix Arabic keyboard while
   typing** in settings if desired.
5. **Customization**: tray icon → **Open cheats.json** to add or edit cheats and durations.

## CI

Pushing to `main` builds the net48 exe in **Build**; pushing a `v*` tag publishes
`GTAV-Cheat-Launcher-Setup-<version>.exe` + `.sha256` in **Release Windows Installer**.
