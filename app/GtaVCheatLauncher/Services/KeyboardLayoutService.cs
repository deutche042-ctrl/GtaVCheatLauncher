using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace GtaVCheatLauncher.Services
{
    /// <summary>
    /// Temporarily switches GTA V's window/thread to the US English keyboard layout while a
    /// cheat is typed, then restores whatever layout the user had. The launcher itself reads
    /// physical scan codes, so its own UI works in Arabic, English or any other layout; only
    /// the game needs en-US because GTA V translates scan codes through its window layout.
    /// </summary>
    public static class KeyboardLayoutService
    {
        private const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
        private const uint KLF_ACTIVATE = 0x00000001;
        private const ushort LanguageEnglishUs = 0x0409;
        private const string EnUsLayoutId = "00000409";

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
                return (false, IntPtr.Zero,
                    "English (United States) keyboard layout is not installed in Windows");
            }

            // Ask the target window itself to switch. DefWindowProc handles this for normal
            // windows, changing the layout stored on that window/thread only.
            PostMessage(windowHandle, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, targetHkl);

            if (await WaitForEnglishLayoutAsync(threadId, timeout).ConfigureAwait(true))
            {
                return (true, previousLayout, null);
            }

            // Some windows ignore WM_INPUTLANGCHANGEREQUEST. Attaching to the target's input
            // queue and activating the layout while attached can still switch it.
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
                        await Task.Delay(60).ConfigureAwait(true);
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
                return (true, previousLayout, null);
            }

            // Final fallback: the standard Alt+Shift layout toggle that Windows itself handles
            // for the foreground window (only when the game actually owns the foreground).
            if (GetForegroundWindow() == windowHandle)
            {
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    await SendAltShiftTapAsync().ConfigureAwait(true);
                    await Task.Delay(140).ConfigureAwait(true);
                    if (IsEnglishUsLayout(GetKeyboardLayout(threadId)))
                    {
                        return (true, previousLayout, null);
                    }
                }
            }

            long currentHkl = GetKeyboardLayout(threadId).ToInt64();
            CrashLog.Write("keyboard layout: could not switch GTA V window to en-US (current=0x" +
                           currentHkl.ToString("X8") + ")");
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

            PostMessage(windowHandle, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, previousLayout);

            // PostMessage is asynchronous: give the target window a moment to process the
            // request before falling back to thread-input activation.
            for (int attempt = 0; attempt < 6; attempt++)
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
                        Thread.Sleep(30);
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

        private static async Task<bool> WaitForEnglishLayoutAsync(uint threadId, TimeSpan timeout)
        {
            DateTime deadline = DateTime.UtcNow + timeout;
            do
            {
                if (IsEnglishUsLayout(GetKeyboardLayout(threadId))) return true;
                await Task.Delay(25).ConfigureAwait(true);
            }
            while (DateTime.UtcNow < deadline);

            return IsEnglishUsLayout(GetKeyboardLayout(threadId));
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

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
    }
}
