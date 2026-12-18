using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace GtaVCheatLauncher.Services
{
    public sealed class InputService
    {
        private Action<bool>? _setKeyboardBlocked;

        public void SetKeyboardBlocker(Action<bool> setKeyboardBlocked)
        {
            _setKeyboardBlocked = setKeyboardBlocked;
        }
        private const int SW_RESTORE = 9;
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;
        private const uint KEYEVENTF_SCANCODE = 0x0008;

        private const ushort SCANCODE_TILDE = 0x29;
        private const ushort SCANCODE_ENTER = 0x1C;
        private const ushort SCANCODE_LSHIFT = 0x2A;
        private const int CharacterGapMs = 10;

        public static Process? FindGtaProcess()
        {
            foreach (string name in new[] { "GTA5", "GTA5_Enhanced" })
            {
                Process[] processes = Process.GetProcessesByName(name);
                for (int i = 0; i < processes.Length; i++)
                {
                    if (processes[i].MainWindowHandle != IntPtr.Zero)
                    {
                        // Dispose the ones we do not return.
                        for (int j = i + 1; j < processes.Length; j++)
                        {
                            processes[j].Dispose();
                        }

                        return processes[i];
                    }

                    processes[i].Dispose();
                }
            }
            return null;
        }

        public static bool IsGtaRunning()
        {
            using Process? process = FindGtaProcess();
            return process != null;
        }

        public async Task<bool> SendCheatCodeAsync(string code, int delayAfterConsoleMs)
        {
            using Process? gta = FindGtaProcess();
            if (gta == null)
            {
                return false;
            }

            IntPtr hwnd = gta.MainWindowHandle;
            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, SW_RESTORE);
                await Task.Delay(120);
            }

            ForceForeground(hwnd);

            // Let the game finish regaining focus before the first keystroke lands.
            await Task.Delay(80);

            _setKeyboardBlocked?.Invoke(true);
            try
            {
                // Open in-game cheat console (~ key, scan code 0x29)
                TapScanCode(SCANCODE_TILDE, shift: false);

                // Configurable pause so the console is fully on screen before typing.
                await Task.Delay(Math.Clamp(delayAfterConsoleMs, 15, 300));

                // Type the code with hardware scan codes (Shift held for letters). GTA V reads
                // raw keyboard scan codes: KEYEVENTF_UNICODE characters are delivered as
                // VK_PACKET and are usually ignored by the game's input layer.
                string upper = code.Trim().ToUpperInvariant();
                foreach (char c in upper)
                {
                    if (!TryGetScanCode(c, out ushort scanCode))
                    {
                        continue;
                    }

                    TapScanCode(scanCode, shift: c is >= 'A' and <= 'Z');
                    await Task.Delay(CharacterGapMs);
                }

                // Small pause, then submit with Enter
                await Task.Delay(20);
                TapScanCode(SCANCODE_ENTER, shift: false);
            }
            finally
            {
                _setKeyboardBlocked?.Invoke(false);
            }

            return true;
        }

        private static void TapScanCode(ushort scanCode, bool shift)
        {
            if (!shift)
            {
                var inputs = new INPUT[2];
                inputs[0] = CreateScanInput(scanCode, keyUp: false);
                inputs[1] = CreateScanInput(scanCode, keyUp: true);
                SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
                return;
            }

            var shifted = new INPUT[4];
            shifted[0] = CreateScanInput(SCANCODE_LSHIFT, keyUp: false);
            shifted[1] = CreateScanInput(scanCode, keyUp: false);
            shifted[2] = CreateScanInput(scanCode, keyUp: true);
            shifted[3] = CreateScanInput(SCANCODE_LSHIFT, keyUp: true);
            SendInput((uint)shifted.Length, shifted, Marshal.SizeOf<INPUT>());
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

        /// <summary>SetForegroundWindow is refused for background processes, so borrow input state.</summary>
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
