using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace GtaVCheatLauncher.Services
{
    /// <summary>
    /// Switches GTA V's window/thread to the US English keyboard layout while a cheat is
    /// typed, then restores whatever layout the user had. The launcher itself reads physical
    /// scan codes, so its own UI works in Arabic, English or any other layout; only the game
    /// needs en-US because GTA V translates scan codes through its window layout.
    /// </summary>
    public static class KeyboardLayoutService
    {
        private const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
        private const uint KLF_ACTIVATE = 0x00000001;
        private const uint SMTO_BLOCK = 0x0001;
        private const uint SMTO_ABORTIFHUNG = 0x0002;
        private const ushort LanguageEnglishUs = 0x0409;
        private const string EnUsLayoutId = "00000409";
        private const int MaxHelperWindows = 48;

        public static bool IsEnglishUsLayout(IntPtr hkl)
        {
            if (hkl == IntPtr.Zero) return false;
            return (hkl.ToInt64() & 0xFFFF) == LanguageEnglishUs;
        }

        /// <summary>
        /// Switches the target window/thread to en-US (best effort) and returns the layout that
        /// was active before the switch so the caller can restore it with <see cref="RestoreLayout"/>.
        /// Only the target window/thread is touched; the user's system default and other apps
        /// are left alone.
        /// </summary>
        public static async Task<(bool Success, IntPtr PreviousLayout, string? Error)> EnsureEnglishUsLayoutAsync(
            IntPtr windowHandle, TimeSpan timeout)
        {
            if (windowHandle == IntPtr.Zero || !IsWindow(windowHandle))
            {
                return (false, IntPtr.Zero, "GTA V window is not available");
            }

            uint threadId = GetWindowThreadProcessId(windowHandle, out _);
            if (threadId == 0)
            {
                return (false, IntPtr.Zero, "Could not inspect the GTA V window thread");
            }

            IntPtr previousLayout = GetKeyboardLayout(threadId);
            if (IsEnglishUsLayout(previousLayout))
            {
                return (true, previousLayout, null);
            }

            IntPtr targetHkl = FindInstalledEnglishLayout();
            if (targetHkl == IntPtr.Zero)
            {
                targetHkl = LoadKeyboardLayout(EnUsLayoutId, KLF_ACTIVATE);
            }

            if (targetHkl == IntPtr.Zero || !IsEnglishUsLayout(targetHkl))
            {
                CrashLog.Write("keyboard layout: English (United States) is not installed");
                return (false, previousLayout,
                    "English (United States) keyboard layout is not installed in Windows");
            }

            DateTime deadline = DateTime.UtcNow + timeout;
            List<IntPtr> windows = CollectThreadWindows(windowHandle, threadId);

            // 1. Ask every window on the game's thread (main window + hidden/helper windows).
            //    A DefWindowProc helper on the same thread applies the request to the whole
            //    thread even when the game's own WndProc ignores the message.
            int posted = PostLayoutRequests(windows, targetHkl);
            if (await WaitForLayoutAsync(threadId, targetHkl,
                    TimeSpan.FromMilliseconds(160), deadline).ConfigureAwait(true))
            {
                CrashLog.Write("keyboard layout: switched via WM_INPUTLANGCHANGEREQUEST (windows=" +
                               windows.Count + ", posted=" + posted + ")");
                return (true, previousLayout, null);
            }

            // 2. Some helper windows only process messages when sent synchronously.
            int sent = SendLayoutRequests(windows, targetHkl);
            if (await WaitForLayoutAsync(threadId, targetHkl,
                    TimeSpan.FromMilliseconds(90), deadline).ConfigureAwait(true))
            {
                CrashLog.Write("keyboard layout: switched via SendMessageTimeout (windows=" +
                               windows.Count + ", sent=" + sent + ")");
                return (true, previousLayout, null);
            }

            // 3. Attach to the game's input queue and activate the layout while attached.
            uint currentThread = GetCurrentThreadId();
            bool attached = false;
            try
            {
                if (currentThread != threadId)
                {
                    attached = AttachThreadInput(currentThread, threadId, true);
                    if (attached)
                    {
                        ActivateKeyboardLayout(targetHkl, 0);
                        await Task.Delay(70).ConfigureAwait(true);
                    }
                }
            }
            catch
            {
                // Fall through to the Alt+Shift fallback.
            }
            finally
            {
                if (attached)
                {
                    AttachThreadInput(currentThread, threadId, false);
                }
            }

            if (IsEnglishUsLayout(GetKeyboardLayout(threadId)))
            {
                CrashLog.Write("keyboard layout: switched via AttachThreadInput");
                return (true, previousLayout, null);
            }

            // 4. System layout hotkeys handled by Windows for the foreground window. These
            //    bypass the game's own WndProc entirely, so they work even when GTA ignores
            //    WM_INPUTLANGCHANGEREQUEST. Try both Alt+Shift and Win+Space.
            if (GetForegroundWindow() == windowHandle)
            {
                int layoutCount = Math.Max(2, GetKeyboardLayoutList(0, null));
                int attempts = Math.Min(16, layoutCount * 4 + 4);
                for (int attempt = 0; attempt < attempts && DateTime.UtcNow < deadline; attempt++)
                {
                    bool useAltShift = attempt % 2 == 0;
                    if (useAltShift)
                    {
                        await SendAltShiftTapAsync().ConfigureAwait(true);
                    }
                    else
                    {
                        await SendWinSpaceTapAsync().ConfigureAwait(true);
                    }

                    await Task.Delay(130).ConfigureAwait(true);
                    if (IsEnglishUsLayout(GetKeyboardLayout(threadId)))
                    {
                        CrashLog.Write("keyboard layout: switched via " +
                                       (useAltShift ? "Alt+Shift" : "Win+Space") + " fallback");
                        return (true, previousLayout, null);
                    }
                }
            }

            long currentHkl = GetKeyboardLayout(threadId).ToInt64();
            CrashLog.Write("keyboard layout: could not switch GTA V window to en-US (current=0x" +
                           currentHkl.ToString("X8") + ", windows=" + windows.Count +
                           ", posted=" + posted + ", sent=" + sent + ")");
            return (false, previousLayout, "Could not switch GTA V keyboard layout to English");
        }

        /// <summary>
        /// Puts the window/thread back on the layout that was active before typing started.
        /// Called even when typing fails part-way through.
        /// </summary>
        public static void RestoreLayout(IntPtr windowHandle, IntPtr previousLayout)
        {
            if (windowHandle == IntPtr.Zero || !IsWindow(windowHandle) || previousLayout == IntPtr.Zero)
            {
                return;
            }

            uint threadId = GetWindowThreadProcessId(windowHandle, out _);
            if (threadId == 0) return;

            IntPtr current = GetKeyboardLayout(threadId);
            if (current == previousLayout) return;

            List<IntPtr> windows = CollectThreadWindows(windowHandle, threadId);
            PostLayoutRequests(windows, previousLayout);

            // PostMessage is asynchronous: give the target thread a moment to process the
            // request before falling back to synchronous delivery / thread-input activation.
            for (int attempt = 0; attempt < 8; attempt++)
            {
                if (GetKeyboardLayout(threadId) == previousLayout) return;
                Thread.Sleep(25);
            }

            SendLayoutRequests(windows, previousLayout);
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (GetKeyboardLayout(threadId) == previousLayout) return;
                Thread.Sleep(25);
            }

            if (GetKeyboardLayout(threadId) == previousLayout) return;

            uint currentThread = GetCurrentThreadId();
            bool attached = false;
            try
            {
                if (currentThread != threadId)
                {
                    attached = AttachThreadInput(currentThread, threadId, true);
                    if (attached)
                    {
                        ActivateKeyboardLayout(previousLayout, 0);
                        Thread.Sleep(35);
                    }
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("keyboard layout restore", ex);
            }
            finally
            {
                if (attached)
                {
                    AttachThreadInput(currentThread, threadId, false);
                }
            }

            if (GetKeyboardLayout(threadId) == previousLayout) return;

            // If the layout was switched via a system hotkey, toggle it back the same way.
            if (GetForegroundWindow() == windowHandle)
            {
                for (int attempt = 0; attempt < 4 && GetKeyboardLayout(threadId) != previousLayout; attempt++)
                {
                    if (attempt % 2 == 0)
                    {
                        SendAltShiftTap();
                    }
                    else
                    {
                        SendWinSpaceTap();
                    }

                    Thread.Sleep(120);
                }
            }
        }

        private static int PostLayoutRequests(List<IntPtr> windows, IntPtr hkl)
        {
            int posted = 0;
            for (int i = 0; i < windows.Count; i++)
            {
                if (PostMessage(windows[i], WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl))
                {
                    posted++;
                }
            }

            return posted;
        }

        private static int SendLayoutRequests(List<IntPtr> windows, IntPtr hkl)
        {
            int sent = 0;
            for (int i = 0; i < windows.Count; i++)
            {
                if (SendMessageTimeout(windows[i], WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl,
                        SMTO_ABORTIFHUNG | SMTO_BLOCK, 40, out _) != IntPtr.Zero)
                {
                    sent++;
                }
            }

            return sent;
        }

        /// <summary>
        /// Collects top-level, child and message-only windows belonging to the target thread.
        /// The main game window is always first; duplicates are removed. Posting the layout
        /// request to all of them lets a hidden DefWindowProc window apply it for the thread.
        /// </summary>
        private static List<IntPtr> CollectThreadWindows(IntPtr mainWindow, uint threadId)
        {
            var result = new List<IntPtr>(16);
            var seen = new HashSet<IntPtr>();

            void Add(IntPtr hwnd)
            {
                if (hwnd == IntPtr.Zero || result.Count >= MaxHelperWindows) return;
                if (seen.Add(hwnd)) result.Add(hwnd);
            }

            Add(mainWindow);

            EnumThreadWindowsProc threadCallback = (hwnd, _) =>
            {
                Add(hwnd);
                return result.Count < MaxHelperWindows;
            };
            EnumThreadWindows(threadId, threadCallback, IntPtr.Zero);
            GC.KeepAlive(threadCallback);

            EnumWindowsProc enumCallback = (hwnd, _) =>
            {
                // GetWindowThreadProcessId returns the thread id as its result.
                uint ownerThread = GetWindowThreadProcessId(hwnd, out uint _pid);
                if (ownerThread == threadId)
                {
                    Add(hwnd);
                }

                return result.Count < MaxHelperWindows;
            };
            EnumWindows(enumCallback, IntPtr.Zero);
            GC.KeepAlive(enumCallback);

            if (IsWindow(mainWindow))
            {
                EnumWindowsProc childCallback = (hwnd, _) =>
                {
                    Add(hwnd);
                    return result.Count < MaxHelperWindows;
                };
                EnumChildWindows(mainWindow, childCallback, IntPtr.Zero);
                GC.KeepAlive(childCallback);
            }

            // Message-only windows (HWND_MESSAGE = -3) are not returned by EnumWindows or
            // EnumThreadWindows, but they are ideal DefWindowProc helpers.
            IntPtr messageChild = IntPtr.Zero;
            for (int i = 0; i < 64 && result.Count < MaxHelperWindows; i++)
            {
                messageChild = FindWindowEx(new IntPtr(-3), messageChild, null, null);
                if (messageChild == IntPtr.Zero) break;

                uint ownerThread = GetWindowThreadProcessId(messageChild, out _);
                if (ownerThread == threadId)
                {
                    Add(messageChild);
                }
            }

            return result;
        }

        private static IntPtr FindInstalledEnglishLayout()
        {
            try
            {
                int count = GetKeyboardLayoutList(0, null);
                if (count <= 0) return IntPtr.Zero;

                IntPtr[] list = new IntPtr[count];
                int written = GetKeyboardLayoutList(count, list);
                for (int i = 0; i < written; i++)
                {
                    if (IsEnglishUsLayout(list[i]))
                    {
                        return list[i];
                    }
                }
            }
            catch
            {
                // Fall through to LoadKeyboardLayout.
            }

            return IntPtr.Zero;
        }

        private static async Task<bool> WaitForLayoutAsync(
            uint threadId, IntPtr targetHkl, TimeSpan maxWait, DateTime deadline)
        {
            DateTime localDeadline = DateTime.UtcNow + maxWait;
            if (localDeadline > deadline) localDeadline = deadline;

            do
            {
                if (GetKeyboardLayout(threadId) == targetHkl ||
                    IsEnglishUsLayout(GetKeyboardLayout(threadId)))
                {
                    return true;
                }

                await Task.Delay(25).ConfigureAwait(true);
            }
            while (DateTime.UtcNow < localDeadline);

            return GetKeyboardLayout(threadId) == targetHkl ||
                   IsEnglishUsLayout(GetKeyboardLayout(threadId));
        }

        private static async Task SendAltShiftTapAsync()
        {
            // Alt down, Shift down, hold, Shift up, Alt up. Windows consumes this as the
            // input-language hotkey for the foreground window.
            Win32Input.SendScan(Win32Input.ScanCodeLAlt, keyUp: false);
            Win32Input.SendScan(Win32Input.ScanCodeLShift, keyUp: false);
            await Task.Delay(45).ConfigureAwait(true);
            Win32Input.SendScan(Win32Input.ScanCodeLShift, keyUp: true);
            Win32Input.SendScan(Win32Input.ScanCodeLAlt, keyUp: true);
        }

        private static void SendAltShiftTap()
        {
            Win32Input.SendScan(Win32Input.ScanCodeLAlt, keyUp: false);
            Win32Input.SendScan(Win32Input.ScanCodeLShift, keyUp: false);
            Thread.Sleep(45);
            Win32Input.SendScan(Win32Input.ScanCodeLShift, keyUp: true);
            Win32Input.SendScan(Win32Input.ScanCodeLAlt, keyUp: true);
        }

        private static async Task SendWinSpaceTapAsync()
        {
            // Win+Space is the second system input-language hotkey and is handled by the
            // Windows shell, not by the game window.
            Win32Input.SendVirtualKey(Win32Input.VkLWin, keyUp: false);
            Win32Input.SendVirtualKey(Win32Input.VkSpace, keyUp: false);
            await Task.Delay(45).ConfigureAwait(true);
            Win32Input.SendVirtualKey(Win32Input.VkSpace, keyUp: true);
            Win32Input.SendVirtualKey(Win32Input.VkLWin, keyUp: true);
        }

        private static void SendWinSpaceTap()
        {
            Win32Input.SendVirtualKey(Win32Input.VkLWin, keyUp: false);
            Win32Input.SendVirtualKey(Win32Input.VkSpace, keyUp: false);
            Thread.Sleep(45);
            Win32Input.SendVirtualKey(Win32Input.VkSpace, keyUp: true);
            Win32Input.SendVirtualKey(Win32Input.VkLWin, keyUp: true);
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        private delegate bool EnumThreadWindowsProc(IntPtr hWnd, IntPtr lParam);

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
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam,
            IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        [DllImport("user32.dll")]
        private static extern bool EnumThreadWindows(uint dwThreadId, EnumThreadWindowsProc lpfn, IntPtr lParam);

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

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
    }
}
