using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace GtaVCheatLauncher.Services
{
    /// <summary>
    /// Switches GTA V's window/thread to the US English keyboard layout before cheat codes
    /// are typed. GTA V maps scan codes through its window's active layout; an Arabic layout
    /// turns cheat codes into gibberish ("..///"), even after the user switches the desktop to
    /// English because the game window keeps its own per-window layout.
    /// </summary>
    public static class KeyboardLayoutService
    {
        private const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
        private const uint KLF_ACTIVATE = 0x00000001;
        private const ushort LanguageEnglishUs = 0x0409;
        private const string EnUsLayoutId = "00000409";
        private static readonly IntPtr EnUsFallbackHkl = new IntPtr(0x04090409);

        public static bool IsEnglishUsLayout(IntPtr hkl)
        {
            if (hkl == IntPtr.Zero) return false;
            return (hkl.ToInt64() & 0xFFFF) == LanguageEnglishUs;
        }

        /// <summary>
        /// Best-effort switch of <paramref name="windowHandle"/> to en-US, verified by polling
        /// that thread's active layout. Only the target window/thread is touched; the user's
        /// system default layout and other applications are left alone.
        /// </summary>
        public static async Task<bool> EnsureEnglishUsLayoutAsync(IntPtr windowHandle, TimeSpan timeout)
        {
            if (windowHandle == IntPtr.Zero || !IsWindow(windowHandle)) return false;

            uint threadId = GetWindowThreadProcessId(windowHandle, out _);
            if (threadId == 0) return false;

            if (IsEnglishUsLayout(GetKeyboardLayout(threadId))) return true;

            IntPtr targetHkl = LoadKeyboardLayout(EnUsLayoutId, KLF_ACTIVATE);
            if (targetHkl == IntPtr.Zero) targetHkl = EnUsFallbackHkl;

            // Ask the target window itself to switch. DefWindowProc handles this for normal
            // windows, changing the layout stored on that window/thread only.
            PostMessage(windowHandle, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, targetHkl);

            if (await WaitForEnglishLayoutAsync(threadId, timeout).ConfigureAwait(true))
            {
                return true;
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

            if (IsEnglishUsLayout(GetKeyboardLayout(threadId))) return true;

            // Final fallback: the standard Alt+Shift layout toggle that Windows itself handles
            // for the foreground window (only when the game actually owns the foreground).
            if (GetForegroundWindow() == windowHandle)
            {
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    await SendAltShiftTapAsync().ConfigureAwait(true);
                    await Task.Delay(140).ConfigureAwait(true);
                    if (IsEnglishUsLayout(GetKeyboardLayout(threadId))) return true;
                }
            }

            bool result = IsEnglishUsLayout(GetKeyboardLayout(threadId));
            if (!result)
            {
                long currentHkl = GetKeyboardLayout(threadId).ToInt64();
                CrashLog.Write("keyboard layout: could not switch GTA V window to en-US (current=0x" +
                               currentHkl.ToString("X8") + ")");
            }
            return result;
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
