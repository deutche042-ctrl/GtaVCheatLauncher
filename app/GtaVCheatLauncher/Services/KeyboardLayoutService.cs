using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace GtaVCheatLauncher.Services
{
    /// <summary>
    /// Temporarily switches only GTA V's window thread to the US English layout while a cheat
    /// is typed, then restores the player's own layout (for example Arabic).
    ///
    /// GTA V translates hardware scan codes through the game thread's keyboard layout, so an
    /// Arabic layout turns cheat letters into gibberish. This service uses one documented,
    /// per-window mechanism: WM_INPUTLANGCHANGEREQUEST delivered with a bounded
    /// SendMessageTimeout. It never injects system hotkeys (Alt+Shift / Win+Space) and never
    /// attaches this process's input queue to the game thread — both of those can hang a busy
    /// game. Failure is non-fatal: the caller still types best-effort with scan codes.
    /// </summary>
    internal static class KeyboardLayoutService
    {
        private const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
        private const uint SMTO_BLOCK = 0x0001;
        private const uint SMTO_ABORTIFHUNG = 0x0002;
        private const ushort LangIdEnglishUs = 0x0409;
        private const string EnUsLayoutId = "00000409";
        private const uint RequestTimeoutMs = 40;
        private const int MaxThreadWindows = 16;

        public static bool IsEnglishUs(IntPtr hkl)
        {
            if (hkl == IntPtr.Zero) return false;
            return (ushort)(hkl.ToInt64() & 0xFFFF) == LangIdEnglishUs;
        }

        /// <summary>
        /// Switches the game window's thread to en-US. Returns the layout that was active
        /// before the call (pass it to <see cref="Restore"/>). <paramref name="switched"/> is
        /// true only when a change was actually requested, so callers can skip the restore
        /// when the game was already on en-US.
        /// </summary>
        public static IntPtr EnsureEnglishUs(IntPtr windowHandle, out bool switched)
        {
            switched = false;
            if (windowHandle == IntPtr.Zero || !IsWindow(windowHandle)) return IntPtr.Zero;

            uint threadId = GetWindowThreadProcessId(windowHandle, out _);
            if (threadId == 0) return IntPtr.Zero;

            IntPtr previous = GetKeyboardLayout(threadId);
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

            if (!RequestLayout(windowHandle, threadId, target))
            {
                long currentHkl = GetKeyboardLayout(threadId).ToInt64();
                CrashLog.Write("keyboard layout: could not switch GTA V to en-US (current=0x" +
                               currentHkl.ToString("X8") + "); typing will continue");
                return previous;
            }

            switched = true;
            return previous;
        }

        /// <summary>Puts the game window's thread back on the layout it had before typing.</summary>
        public static void Restore(IntPtr windowHandle, IntPtr previousLayout)
        {
            if (windowHandle == IntPtr.Zero || !IsWindow(windowHandle) || previousLayout == IntPtr.Zero)
            {
                return;
            }

            uint threadId = GetWindowThreadProcessId(windowHandle, out _);
            if (threadId == 0) return;
            if (LayoutMatches(GetKeyboardLayout(threadId), previousLayout)) return;

            RequestLayout(windowHandle, threadId, previousLayout);
        }

        private static bool RequestLayout(IntPtr mainWindow, uint threadId, IntPtr hkl)
        {
            IntPtr result;

            // The game's window procedure receives sent messages even while rendering;
            // a 40 ms timeout keeps a hung window from blocking the caller.
            SendMessageTimeout(mainWindow, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl,
                SMTO_ABORTIFHUNG | SMTO_BLOCK, RequestTimeoutMs, out result);
            if (WaitForLayout(threadId, hkl, 100)) return true;

            // Helper/hidden windows on the same thread use DefWindowProc, which applies
            // the request to the whole thread even when the main WndProc ignores it.
            List<IntPtr> windows = CollectThreadWindows(mainWindow, threadId);
            for (int i = 0; i < windows.Count; i++)
            {
                if (windows[i] == mainWindow) continue;

                SendMessageTimeout(windows[i], WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl,
                    SMTO_ABORTIFHUNG | SMTO_BLOCK, RequestTimeoutMs, out result);
                if (WaitForLayout(threadId, hkl, 45)) return true;
            }

            return WaitForLayout(threadId, hkl, 60);
        }

        private static bool WaitForLayout(uint threadId, IntPtr target, int timeoutMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (true)
            {
                if (LayoutMatches(GetKeyboardLayout(threadId), target)) return true;
                if (DateTime.UtcNow >= deadline) return false;
                Thread.Sleep(15);
            }
        }

        private static bool LayoutMatches(IntPtr current, IntPtr target)
        {
            if (current == target) return true;
            // Any en-US layout variant is fine while typing; for a non-English restore
            // target only the exact previous handle counts.
            return IsEnglishUs(target) && IsEnglishUs(current);
        }

        private static List<IntPtr> CollectThreadWindows(IntPtr mainWindow, uint threadId)
        {
            var result = new List<IntPtr>(8);
            var seen = new HashSet<IntPtr>();

            void Add(IntPtr hwnd)
            {
                if (hwnd == IntPtr.Zero || result.Count >= MaxThreadWindows) return;
                if (seen.Add(hwnd)) result.Add(hwnd);
            }

            Add(mainWindow);

            EnumWindowsProc threadCallback = (hwnd, _) =>
            {
                Add(hwnd);
                return result.Count < MaxThreadWindows;
            };
            EnumThreadWindows(threadId, threadCallback, IntPtr.Zero);
            GC.KeepAlive(threadCallback);

            EnumWindowsProc enumCallback = (hwnd, lParam) =>
            {
                uint ownerThread = GetWindowThreadProcessId(hwnd, out uint _pid);
                if (ownerThread == threadId) Add(hwnd);
                return result.Count < MaxThreadWindows;
            };
            EnumWindows(enumCallback, IntPtr.Zero);
            GC.KeepAlive(enumCallback);

            if (IsWindow(mainWindow))
            {
                EnumWindowsProc childCallback = (hwnd, _) =>
                {
                    Add(hwnd);
                    return result.Count < MaxThreadWindows;
                };
                EnumChildWindows(mainWindow, childCallback, IntPtr.Zero);
                GC.KeepAlive(childCallback);
            }

            return result;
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

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll")]
        private static extern int GetKeyboardLayoutList(int nBuff, [Out] IntPtr[]? lpList);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadKeyboardLayout(string pwszKLID, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam,
            IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        [DllImport("user32.dll")]
        private static extern bool EnumThreadWindows(uint dwThreadId, EnumWindowsProc lpfn, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);
    }
}
