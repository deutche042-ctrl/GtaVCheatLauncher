# GTA V Cheat Launcher (.NET 8 WPF)

Lightweight, external, mod-free GTA V PC Story Mode cheat launcher and click-through HUD overlay.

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
   - Type to search, **`Up`/`Down`** to select, **`Enter`** to activate, **`Esc`/`Insert`** to close.
   - Activating **`PAINKILLER`** (or any cheat with `"durationSeconds"` in `cheats.json`) starts the click-through Timer HUD pill (`05:00` countdown, amber/red highlight in the final 15 seconds, chime on expiration).
4. **Keyboard layout**: cheat codes are typed with hardware scan codes; before typing, the launcher automatically switches GTA V's window to the US English layout without changing your Windows layout. Disable **Force English Layout in GTA V** in the menu settings if you prefer to manage it yourself.
5. **Customization**: Right-click the System Tray icon → **Open cheats.json** to add or edit cheats and durations without recompiling.
