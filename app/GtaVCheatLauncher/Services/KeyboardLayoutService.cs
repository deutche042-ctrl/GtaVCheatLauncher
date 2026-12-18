using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace GtaVCheatLauncher.Services
{
    /// <summary>
    /// Temporarily switches GTA V to the US English keyboard layout while a cheat is typed,
    /// then restores the player's own layout (for example Arabic).
    ///
    /// GTA V translates scan codes through the keyboard layout of its input/message thread,
    /// so an Arabic layout turns "PAINKILLER" into gibberish (//..). The main game window is
    /// not always the thread that translates input, so the request is sent to every window
    /// of the game process (all threads). If the foreground window's thread still reports a
    /// non-English layout, a silent Alt+Shift tap (the same hotkey the player would press)
    /// is used and verified. Nothing is sent blindly: the layout is always re-checked with
    /// GetKeyboardLayout after every step. If the switch cannot be verified the caller just
    /// types best-effort — it never aborts or blocks.
    /// </summary>
    internal static class KeyboardLayoutService
    {
        private const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
        private const uint SMTO_BLOCK = 0x0001;
        private const uint SMTO_ABORTIFHUNG = 0x0002;
        private const ushort LangIdEnglishUs = 0x0409;
        private const string EnUsLayoutId = "00000409";
        private const uint RequestTimeoutMs = 35;
        private const int MaxWindows = 24;
        private const int MaxHotkeyTaps = 8;
        private const uint TH32CS_SNAPTHREAD = 0x00000004;
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_SCANCODE = 0x0008;

        private const ushort ScanCodeLShift = 0x2A;
        private const ushort ScanCodeLAlt = 0x38;

        public static bool IsEnglishUs(IntPtr hkl)
        {
            if (hkl == IntPtr.Zero) return false;
            return (ushort)(hkl.ToInt64() & 0xFFFF) == LangIdEnglishUs;
        }

        /// <summary>
        /// Switches the game to en-US. <paramref name="targetHwnd"/> should be the game window
        /// that currently owns the foreground. Returns the layout that was active on the
        /// foreground thread before the call; <paramref name="switched"/> is true only when the
        /// layout actually changed and must be restored with <see cref="Restore"/>.
        /// </summary>
        public static IntPtr EnsureEnglishUs(IntPtr targetHwnd, uint gamePid, out bool switched)
        {
            switched = false;
            if (targetHwnd == IntPtr.Zero || !IsWindow(targetHwnd)) return IntPtr.Zero;

            uint fgThread = GetWindowThreadProcessId(targetHwnd, out _);
            if (fgThread == 0) return IntPtr.Zero;

            IntPtr previous = GetKeyboardLayout(fgThread);
            if (IsEnglishUs(previous))
            {
                return previous;
            }

            IntPtr target = FindInstalledEnglishLayout();
            if (target == IntPtr.Zero)
            {
                // Load the layout for this session; flags = 0 avoids changing any active window.
                target = LoadKeyboardLayout(EnUsLayoutId, 0);
            }

            if (target == IntPtr.Zero || !IsEnglishUs(target))
            {
                CrashLog.Write("keyboard layout: English (United States) is not installed");
                return previous;
            }

            List<IntPtr> windows = CollectGameWindows(gamePid, targetHwnd);
            List<uint> threads = CollectGameThreads(gamePid);
            int nonEnglishBefore = CountNonEnglish(threads);

            // 1. Per-window request to every window of the game process (all threads).
            SendLayoutRequests(windows, target);
            if (WaitForThreadLayout(fgThread, target, 120))
            {
                CrashLog.Write("keyboard layout: switched via WM_INPUTLANGCHANGEREQUEST (" +
                               "windows=" + windows.Count + ", threads=" + threads.Count +
                               ", non-en game threads before=" + nonEnglishBefore + ")");
                switched = true;
                return previous;
            }

            // 2. Some game threads own no window; try the thread's own windows once more
            //    and then shared-input activation while briefly attached to the game thread.
            if (TryActivateAttached(fgThread, target) && WaitForThreadLayout(fgThread, target, 120))
            {
                CrashLog.Write("keyboard layout: switched via attached ActivateKeyboardLayout (" +
                               "windows=" + windows.Count + ", threads=" + threads.Count + ")");
                switched = true;
                return previous;
            }

            // 3. Silent system hotkey fallback: Alt+Shift is what the player would press to
            //    switch to English. Verify after every tap instead of spamming it.
            int taps = TapUntilEnglish(targetHwnd, gamePid, target);
            if (taps > 0)
            {
                CrashLog.Write("keyboard layout: switched via Alt+Shift after " + taps + " tap(s) (" +
                               "windows=" + windows.Count + ", threads=" + threads.Count + ")");
                switched = true;
                return previous;
            }

            long currentHkl = GetKeyboardLayout(fgThread).ToInt64();
            CrashLog.Write("keyboard layout: could not switch GTA V to en-US (fg=0x" +
                           currentHkl.ToString("X8") + ", windows=" + windows.Count +
                           ", threads=" + threads.Count + ", non-en game threads=" +
                           CountNonEnglish(threads) + "); typing will continue");
            return previous;
        }

        /// <summary>Puts the game back on the layout it had before typing.</summary>
        public static void Restore(IntPtr targetHwnd, uint gamePid, IntPtr previousLayout)
        {
            if (targetHwnd == IntPtr.Zero || !IsWindow(targetHwnd) || previousLayout == IntPtr.Zero)
            {
                return;
            }

            uint fgThread = GetWindowThreadProcessId(targetHwnd, out _);
            if (fgThread == 0) return;
            if (LayoutMatches(GetKeyboardLayout(fgThread), previousLayout)) return;

            List<IntPtr> windows = CollectGameWindows(gamePid, targetHwnd);
            SendLayoutRequests(windows, previousLayout);
            if (WaitForThreadLayout(fgThread, previousLayout, 120)) return;

            if (TryActivateAttached(fgThread, previousLayout) &&
                WaitForThreadLayout(fgThread, previousLayout, 100))
            {
                return;
            }

            // Last resort: toggle back through the same silent system hotkey.
            for (int attempt = 0; attempt < MaxHotkeyTaps; attempt++)
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return;
                GetWindowThreadProcessId(fg, out uint fgPid);
                if (gamePid != 0 && fgPid != gamePid) return;

                SendAltShiftTap();
                Thread.Sleep(110);

                if (LayoutMatches(GetKeyboardLayout(fgThread), previousLayout)) return;
            }
        }

        private static int TapUntilEnglish(IntPtr targetHwnd, uint gamePid, IntPtr target)
        {
            for (int attempt = 1; attempt <= MaxHotkeyTaps; attempt++)
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return 0;
                GetWindowThreadProcessId(fg, out uint fgPid);
                if (gamePid != 0 && fgPid != gamePid) return 0;

                SendAltShiftTap();
                Thread.Sleep(110);

                uint fgThread = GetWindowThreadProcessId(targetHwnd, out _);
                if (IsEnglishUs(GetKeyboardLayout(fgThread)))
                {
                    return attempt;
                }
            }

            return 0;
        }

        private static void SendLayoutRequests(List<IntPtr> windows, IntPtr hkl)
        {
            IntPtr result;
            for (int i = 0; i < windows.Count; i++)
            {
                SendMessageTimeout(windows[i], WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl,
                    SMTO_ABORTIFHUNG | SMTO_BLOCK, RequestTimeoutMs, out result);
            }
        }

        private static bool TryActivateAttached(uint targetThread, IntPtr hkl)
        {
            uint currentThread = GetCurrentThreadId();
            if (currentThread == targetThread) return false;

            bool attached = false;
            try
            {
                attached = AttachThreadInput(currentThread, targetThread, true);
                if (!attached) return false;
                ActivateKeyboardLayout(hkl, 0);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (attached)
                {
                    AttachThreadInput(currentThread, targetThread, false);
                }
            }
        }

        private static bool WaitForThreadLayout(uint threadId, IntPtr target, int timeoutMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (true)
            {
                if (LayoutMatches(GetKeyboardLayout(threadId), target)) return true;
                if (DateTime.UtcNow >= deadline) return false;
                Thread.Sleep(12);
            }
        }

        private static bool LayoutMatches(IntPtr current, IntPtr target)
        {
            if (current == target) return true;
            // Any en-US variant counts as success while typing; for restoring a non-English
            // layout the exact previous handle is required.
            return IsEnglishUs(target) && IsEnglishUs(current);
        }

        private static List<IntPtr> CollectGameWindows(uint gamePid, IntPtr primary)
        {
            var result = new List<IntPtr>(8);
            var seen = new HashSet<IntPtr>();

            void Add(IntPtr hwnd)
            {
                if (hwnd == IntPtr.Zero || result.Count >= MaxWindows) return;
                if (seen.Add(hwnd)) result.Add(hwnd);
            }

            Add(primary);

            if (gamePid != 0)
            {
                // Every top-level window of the game process (all threads).
                EnumWindowsProc topLevel = (hwnd, lParam) =>
                {
                    GetWindowThreadProcessId(hwnd, out uint pid);
                    if (pid == gamePid) Add(hwnd);
                    return result.Count < MaxWindows;
                };
                EnumWindows(topLevel, IntPtr.Zero);
                GC.KeepAlive(topLevel);

                // Child windows of the game's top-level windows.
                int topCount = result.Count;
                for (int i = 0; i < topCount && result.Count < MaxWindows; i++)
                {
                    IntPtr parent = result[i];
                    EnumWindowsProc child = (hwnd, lParam) =>
                    {
                        Add(hwnd);
                        return result.Count < MaxWindows;
                    };
                    EnumChildWindows(parent, child, IntPtr.Zero);
                    GC.KeepAlive(child);
                }

                // Windows owned by every thread of the game process.
                List<uint> threads = CollectGameThreads(gamePid);
                for (int i = 0; i < threads.Count && result.Count < MaxWindows; i++)
                {
                    uint threadId = threads[i];
                    EnumWindowsProc threadWindow = (hwnd, lParam) =>
                    {
                        Add(hwnd);
                        return result.Count < MaxWindows;
                    };
                    EnumThreadWindows(threadId, threadWindow, IntPtr.Zero);
                    GC.KeepAlive(threadWindow);
                }

                // Message-only helper windows (not returned by EnumWindows).
                IntPtr messageChild = IntPtr.Zero;
                for (int i = 0; i < 64 && result.Count < MaxWindows; i++)
                {
                    messageChild = FindWindowEx(new IntPtr(-3), messageChild, null, null);
                    if (messageChild == IntPtr.Zero) break;

                    GetWindowThreadProcessId(messageChild, out uint pid);
                    if (pid == gamePid) Add(messageChild);
                }
            }

            return result;
        }

        private static List<uint> CollectGameThreads(uint gamePid)
        {
            var threads = new List<uint>(16);
            if (gamePid == 0) return threads;

            IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0);
            if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return threads;

            try
            {
                var entry = new THREADENTRY32 { dwSize = (uint)Marshal.SizeOf(typeof(THREADENTRY32)) };
                if (Thread32First(snapshot, ref entry))
                {
                    do
                    {
                        if (entry.th32OwnerProcessID == gamePid && threads.Count < 256)
                        {
                            threads.Add(entry.th32ThreadID);
                        }
                    }
                    while (Thread32Next(snapshot, ref entry));
                }
            }
            finally
            {
                CloseHandle(snapshot);
            }

            return threads;
        }

        private static int CountNonEnglish(List<uint> threads)
        {
            int count = 0;
            for (int i = 0; i < threads.Count; i++)
            {
                if (!IsEnglishUs(GetKeyboardLayout(threads[i]))) count++;
            }

            return count;
        }

        private static void SendAltShiftTap()
        {
            var inputs = new INPUT[4];
            inputs[0] = CreateScanInput(ScanCodeLAlt, keyUp: false);
            inputs[1] = CreateScanInput(ScanCodeLShift, keyUp: false);
            inputs[2] = CreateScanInput(ScanCodeLShift, keyUp: true);
            inputs[3] = CreateScanInput(ScanCodeLAlt, keyUp: true);
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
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

        private static IntPtr FindInstalledEnglishLayout()
        {
            try
            {
                int count = GetKeyboardLayoutList(0, null);
                if (count <= 0) return IntPtr.Zero;

                var list = new IntPtr[count];
                int written = GetKeyboardLayoutList(count, list);
                for (int i = 0; i < written; i++)
                {
                    if (IsEnglishUs(list[i])) return list[i];
                }
            }
            catch
            {
                // Fall through to LoadKeyboardLayout.
            }

            return IntPtr.Zero;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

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

        [StructLayout(LayoutKind.Sequential)]
        private struct THREADENTRY32
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ThreadID;
            public uint th32OwnerProcessID;
            public int tpBasePri;
            public int tpDeltaPri;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll")]
        private static extern int GetKeyboardLayoutList(int nBuff, [Out] IntPtr[]? lpList);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadKeyboardLayout(string pwszKLID, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr ActivateKeyboardLayout(IntPtr hkl, uint flags);

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam,
            IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        [DllImport("user32.dll")]
        private static extern bool EnumThreadWindows(uint dwThreadId, EnumWindowsProc lpfn, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter,
            string? lpszClass, string? lpszWindow);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool Thread32First(IntPtr hSnapshot, ref THREADENTRY32 lpte);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool Thread32Next(IntPtr hSnapshot, ref THREADENTRY32 lpte);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr hObject);
    }
}
