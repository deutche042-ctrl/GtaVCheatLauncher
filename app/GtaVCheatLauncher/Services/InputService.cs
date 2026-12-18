using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GtaVCheatLauncher.Services
{
    public sealed class InputService
    {
        private const int SW_RESTORE = 9;
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_SCANCODE = 0x0008;

        private const ushort SCANCODE_TILDE = 0x29;
        private const ushort SCANCODE_ENTER = 0x1C;
        private const ushort SCANCODE_LSHIFT = 0x2A;
        private const int CharacterGapMs = 10;
        private const int ConsoleDelayMinMs = 15;
        private const int ConsoleDelayMaxMs = 300;
        private const int GW_OWNER = 4;

        private static readonly string[] GtaProcessNames = { "GTA5", "GTA5_Enhanced" };

        private readonly SemaphoreSlim _sendGate = new SemaphoreSlim(1, 1);
        private Action<bool>? _setKeyboardBlocked;

        public string? LastFailureMessage { get; private set; }

        public void SetKeyboardBlocker(Action<bool> setKeyboardBlocked)
        {
            _setKeyboardBlocked = setKeyboardBlocked;
        }

        private static int CurrentProcessId()
        {
            using (Process self = Process.GetCurrentProcess())
            {
                return self.Id;
            }
        }

        private static HashSet<uint> GetGtaProcessIds()
        {
            var ids = new HashSet<uint>();
            foreach (string name in GtaProcessNames)
            {
                try
                {
                    Process[] processes = Process.GetProcessesByName(name);
                    foreach (Process process in processes)
                    {
                        try
                        {
                            ids.Add((uint)process.Id);
                        }
                        finally
                        {
                            process.Dispose();
                        }
                    }
                }
                catch
                {
                    // Ignore and try the next process name.
                }
            }

            return ids;
        }

        /// <summary>
        /// Finds the game's real main window: the largest visible, unowned top-level window
        /// belonging to GTA5 / GTA5_Enhanced, or (for renamed executables) with the game's
        /// grcWindow class / "Grand Theft Auto V" title. Picking the largest window matters
        /// because GTA V creates several windows and MainWindowHandle is not always the one
        /// that owns keyboard input.
        /// </summary>
        public static IntPtr FindGtaWindow()
        {
            HashSet<uint> gamePids = GetGtaProcessIds();
            int ownPid = CurrentProcessId();
            IntPtr bestHandle = IntPtr.Zero;
            long bestArea = 0;

            EnumWindowsProc callback = (candidate, _) =>
            {
                if (!IsWindowVisible(candidate)) return true;
                if (GetWindow(candidate, GW_OWNER) != IntPtr.Zero) return true;

                GetWindowThreadProcessId(candidate, out uint pid);
                if ((int)pid == ownPid) return true;

                bool isGame = gamePids.Contains(pid);
                if (!isGame)
                {
                    string className = GetClassNameString(candidate);
                    if (className.Equals("grcWindow", StringComparison.OrdinalIgnoreCase))
                    {
                        isGame = true;
                    }
                    else
                    {
                        string title = GetWindowTitle(candidate);
                        isGame = title.StartsWith("Grand Theft Auto V", StringComparison.OrdinalIgnoreCase);
                    }
                }

                if (!isGame) return true;

                if (!GetWindowRect(candidate, out RECT rect)) return true;
                long area = (long)(rect.Right - rect.Left) * (rect.Bottom - rect.Top);
                if (area > bestArea)
                {
                    bestArea = area;
                    bestHandle = candidate;
                }

                return true;
            };

            EnumWindows(callback, IntPtr.Zero);
            GC.KeepAlive(callback);
            return bestHandle;
        }

        public static bool IsGtaRunning()
        {
            return FindGtaWindow() != IntPtr.Zero;
        }

        private static bool IsGtaProcessRunning()
        {
            return GetGtaProcessIds().Count > 0;
        }

        private static string GetWindowTitle(IntPtr hwnd)
        {
            var builder = new StringBuilder(256);
            GetWindowText(hwnd, builder, builder.Capacity);
            return builder.ToString();
        }

        private static string GetClassNameString(IntPtr hwnd)
        {
            var builder = new StringBuilder(256);
            GetClassName(hwnd, builder, builder.Capacity);
            return builder.ToString();
        }

        /// <summary>
        /// Types a cheat code into GTA V. Calls are serialized so a manual activation and an
        /// auto-renew can never interleave scan codes. Returns false with a user-facing reason
        /// in <see cref="LastFailureMessage"/> only when the cheat could not be sent.
        /// </summary>
        public async Task<bool> SendCheatCodeAsync(string code, int delayAfterConsoleMs, bool autoSwitchKeyboardLayout = true)
        {
            LastFailureMessage = null;
            await _sendGate.WaitAsync().ConfigureAwait(true);

            IntPtr hwnd = IntPtr.Zero;
            uint gamePid = 0;
            bool blocked = false;
            bool layoutSwitched = false;
            IntPtr previousLayout = IntPtr.Zero;

            try
            {
                string upper = (code ?? string.Empty).Trim().ToUpperInvariant();
                if (upper.Length == 0)
                {
                    LastFailureMessage = "Cheat code is empty";
                    return false;
                }

                hwnd = FindGtaWindow();
                if (hwnd == IntPtr.Zero && IsGtaProcessRunning())
                {
                    // The process exists but its window is still being created (loading screen).
                    for (int attempt = 0; attempt < 8 && hwnd == IntPtr.Zero; attempt++)
                    {
                        await Task.Delay(150).ConfigureAwait(true);
                        hwnd = FindGtaWindow();
                    }
                }

                if (hwnd == IntPtr.Zero)
                {
                    bool processRunning = IsGtaProcessRunning();
                    LastFailureMessage = processRunning
                        ? "GTA V is still loading — wait for the game window"
                        : "GTA V is not running";
                    CrashLog.Write("input: GTA window not found (process running=" + processRunning + ")");
                    return false;
                }

                GetWindowThreadProcessId(hwnd, out gamePid);
                IntPtr mainGameWindow = hwnd;

                CrashLog.Write("input: sending " + upper + " to hwnd=0x" + hwnd.ToInt64().ToString("X") +
                               " class=" + GetClassNameString(hwnd) +
                               " title=" + GetWindowTitle(hwnd) + " pid=" + gamePid);

                if (IsIconic(hwnd))
                {
                    ShowWindow(hwnd, SW_RESTORE);
                    await Task.Delay(120).ConfigureAwait(true);
                }

                ForceForeground(mainGameWindow);

                // Let the game finish regaining focus before the first keystroke lands.
                await Task.Delay(80).ConfigureAwait(true);

                // The window that actually owns the foreground receives the keys. It can be an
                // owned/popup window of the game instead of the main one.
                if (!TryAdoptGameForeground(ref hwnd, gamePid))
                {
                    ForceForeground(mainGameWindow);
                    await Task.Delay(110).ConfigureAwait(true);
                    if (!TryAdoptGameForeground(ref hwnd, gamePid))
                    {
                        LastFailureMessage = "GTA V did not take the foreground";
                        CrashLog.Write("input: GTA V did not take the foreground (fg=0x" +
                                       GetForegroundWindow().ToInt64().ToString("X") + ")");
                        return false;
                    }
                }

                // With an Arabic (or any non-English) layout GTA V turns scan codes into
                // gibberish such as "//..". Switch the game to en-US while typing, then
                // restore the player's layout in the finally block.
                if (autoSwitchKeyboardLayout)
                {
                    previousLayout = KeyboardLayoutService.EnsureEnglishUs(hwnd, gamePid, out layoutSwitched);
                    if (layoutSwitched)
                    {
                        await Task.Delay(35).ConfigureAwait(true);
                        if (!TryAdoptGameForeground(ref hwnd, gamePid))
                        {
                            LastFailureMessage = "GTA V did not take the foreground";
                            return false;
                        }
                    }
                }

                _setKeyboardBlocked?.Invoke(true);
                blocked = true;

                // Open the in-game cheat console (~ key, scan code 0x29).
                if (!TapScanCode(SCANCODE_TILDE, shift: false))
                {
                    LastFailureMessage = DescribeSendInputFailure("opening the cheat console");
                    return false;
                }

                // Configurable pause so the console is fully on screen before typing.
                await Task.Delay(SettingsService.Clamp(delayAfterConsoleMs, ConsoleDelayMinMs, ConsoleDelayMaxMs))
                    .ConfigureAwait(true);

                // Type the code with hardware scan codes (Shift held for letters). GTA V reads
                // raw keyboard scan codes, so the game thread must be on the US layout.
                foreach (char c in upper)
                {
                    if (!TryGetScanCode(c, out ushort scanCode))
                    {
                        continue;
                    }

                    if (!TapScanCode(scanCode, shift: c >= 'A' && c <= 'Z'))
                    {
                        LastFailureMessage = DescribeSendInputFailure("typing " + c);
                        return false;
                    }

                    await Task.Delay(CharacterGapMs).ConfigureAwait(true);
                }

                // Small pause, then submit with Enter.
                await Task.Delay(20).ConfigureAwait(true);
                if (!TapScanCode(SCANCODE_ENTER, shift: false))
                {
                    LastFailureMessage = DescribeSendInputFailure("submitting the cheat");
                    return false;
                }

                // Let the game consume the final key before the layout is restored.
                await Task.Delay(110).ConfigureAwait(true);
                return true;
            }
            catch (Exception ex)
            {
                CrashLog.Write("SendCheatCodeAsync", ex);
                LastFailureMessage = "Input failed: " + ex.Message;
                return false;
            }
            finally
            {
                // Restore the player's own layout (for example Arabic) even if typing failed
                // part-way. Only the game was ever touched.
                if (layoutSwitched)
                {
                    try
                    {
                        KeyboardLayoutService.Restore(hwnd, gamePid, previousLayout);
                    }
                    catch (Exception ex)
                    {
                        CrashLog.Write("restore keyboard layout", ex);
                    }
                }

                if (blocked)
                {
                    try
                    {
                        _setKeyboardBlocked?.Invoke(false);
                    }
                    catch
                    {
                        // Never let cleanup mask the original result.
                    }
                }

                _sendGate.Release();
            }
        }

        /// <summary>
        /// If the current foreground window belongs to the game process, make it the typing
        /// target and return true.
        /// </summary>
        private static bool TryAdoptGameForeground(ref IntPtr hwnd, uint gamePid)
        {
            IntPtr foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero) return false;

            GetWindowThreadProcessId(foreground, out uint fgPid);
            if (gamePid != 0 && fgPid != gamePid) return false;

            hwnd = foreground;
            return true;
        }

        private static string DescribeSendInputFailure(string stage)
        {
            int error = Marshal.GetLastWin32Error();
            CrashLog.Write("input: SendInput failed while " + stage + " (win32 error=" + error + ")");
            return error == 5
                ? "Windows blocked keyboard input — run the launcher as administrator"
                : "Windows blocked keyboard input (error " + error + ")";
        }

        private static bool TapScanCode(ushort scanCode, bool shift)
        {
            if (!shift)
            {
                var inputs = new INPUT[2];
                inputs[0] = CreateScanInput(scanCode, keyUp: false);
                inputs[1] = CreateScanInput(scanCode, keyUp: true);
                return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) == inputs.Length;
            }

            var shifted = new INPUT[4];
            shifted[0] = CreateScanInput(SCANCODE_LSHIFT, keyUp: false);
            shifted[1] = CreateScanInput(scanCode, keyUp: false);
            shifted[2] = CreateScanInput(scanCode, keyUp: true);
            shifted[3] = CreateScanInput(SCANCODE_LSHIFT, keyUp: true);
            return SendInput((uint)shifted.Length, shifted, Marshal.SizeOf<INPUT>()) == shifted.Length;
        }

        /// <summary>Hardware scan code (Set 1) for the characters cheat codes use.</summary>
        private static bool TryGetScanCode(char c, out ushort scanCode)
        {
            scanCode = c switch
            {
                'A' => 0x1E, 'B' => 0x30, 'C' => 0x2E, 'D' => 0x20, 'E' => 0x12,
                'F' => 0x21, 'G' => 0x22, 'H' => 0x23, 'I' => 0x17, 'J' => 0x24,
                'K' => 0x25, 'L' => 0x26, 'M' => 0x32, 'N' => 0x31, 'O' => 0x18,
                'P' => 0x19, 'Q' => 0x10, 'R' => 0x13, 'S' => 0x1F, 'T' => 0x14,
                'U' => 0x16, 'V' => 0x2F, 'W' => 0x11, 'X' => 0x2D, 'Y' => 0x15,
                'Z' => 0x2C,
                '1' => 0x02, '2' => 0x03, '3' => 0x04, '4' => 0x05, '5' => 0x06,
                '6' => 0x07, '7' => 0x08, '8' => 0x09, '9' => 0x0A, '0' => 0x0B,
                ' ' => 0x39,
                _ => (ushort)0,
            };

            return scanCode != 0;
        }

        /// <summary>SetForegroundWindow is refused for background processes, so borrow input state briefly.</summary>
        private static void ForceForeground(IntPtr hwnd)
        {
            uint targetThread = GetWindowThreadProcessId(hwnd, out _);
            uint currentThread = GetCurrentThreadId();

            if (targetThread != 0 && targetThread != currentThread)
            {
                AttachThreadInput(currentThread, targetThread, true);
                try
                {
                    SetForegroundWindow(hwnd);
                    BringWindowToTop(hwnd);
                }
                finally
                {
                    AttachThreadInput(currentThread, targetThread, false);
                }
            }
            else
            {
                SetForegroundWindow(hwnd);
            }
        }

        private static INPUT CreateScanInput(ushort scanCode, bool keyUp)
        {
            uint flags = KEYEVENTF_SCANCODE | (keyUp ? KEYEVENTF_KEYUP : 0);
            return new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = scanCode,
                        dwFlags = flags,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, int uCmd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }
    }
}
