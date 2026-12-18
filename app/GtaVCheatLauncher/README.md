# GTA V Cheat Launcher (.NET 8 WPF)

Lightweight, external, mod-free GTA V PC Story Mode cheat launcher with a dark glass overlay menu and click-through countdown HUD. Works with Arabic and English keyboard layouts.

## Build Single-File Executable (Windows)

Requires [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). Run `build.bat` or execute:

```cmd
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

Output path:
`bin\Release\net8.0-windows\win-x64\publish\GtaVCheatLauncher.exe`

## Usage Notes

1. **Windowed Borderless Mode**: In GTA V graphics settings, set Display Mode to **Windowed Borderless** so the overlay menu and timer HUD stay visible above the game.
2. **Administrator Privileges**: If GTA V is launched as Administrator (e.g., via certain launchers), run `GtaVCheatLauncher.exe` as **Administrator** as well so Windows UIPI allows `SendInput` and global `Insert` hotkey detection.
3. **Controls**:
   - Press **`Insert`** anywhere to toggle the cheat menu. The menu is a non-activating overlay, so GTA V keeps foreground while it is open.
   - Type to search, **`Up`/`Down`** to select, **`Enter`** to activate, **`Esc`/`Insert`** to close. Search, arrows, Backspace and Ctrl+A work on **Arabic and English** layouts because characters are resolved from physical scan codes.
   - Use the category pills (All / Player / Wanted / Weapons / Vehicles / World) to filter; the settings popover has console delay, renew grace, auto-renew, HUD lock, layout and Reset HUD controls.
   - Activating **`PAINKILLER`** (or any cheat with `"durationSeconds"` in `cheats.json`) starts the click-through glass Timer HUD pill (`05:00` countdown, amber/red highlight in the final 15 seconds, chime on expiration). Unlock **Lock Timer HUD** in settings to drag it.
4. **Keyboard layout**: cheat codes are typed with hardware scan codes. Before typing, the launcher temporarily switches GTA V's window to the US English layout, then restores your previous layout (for example Arabic) even if typing fails half-way. Your Windows layout and other apps are unchanged. Disable **Force English Layout in GTA V** in the menu settings to manage it yourself; if en-US is not installed, nothing is typed and a clear error is shown.
5. **Customization**: Right-click the System Tray icon → **Open cheats.json** to add or edit cheats and durations without recompiling.

## CI build

Pushing to `main` or running the **Build Windows app** workflow builds the self-contained single-file exe on `windows-latest` and uploads it as the `GtaVCheatLauncher-win-x64` artifact.
