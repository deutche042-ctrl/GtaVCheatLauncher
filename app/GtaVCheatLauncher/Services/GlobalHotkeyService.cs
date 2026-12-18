using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GtaVCheatLauncher.Services
{
    public sealed class GlobalHotkeyService : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int VK_INSERT = 0x2D;
        private const int LLKHF_INJECTED = 0x10;

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        private readonly LowLevelKeyboardProc _hookProc;
        private IntPtr _hookId = IntPtr.Zero;
        private bool _insertDown;

        public volatile bool BlockPhysicalKeyboard;

        public event Action? HotkeyPressed;

        public GlobalHotkeyService(IntPtr _unusedHwnd)
        {
            _hookProc = HookCallback;
            using Process curProcess = Process.GetCurrentProcess();
            using ProcessModule? curModule = curProcess.MainModule;
            IntPtr hMod = curModule != null ? GetModuleHandle(curModule.ModuleName) : IntPtr.Zero;
            _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, hMod, 0);
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int flags = Marshal.ReadInt32(lParam, 8);
                bool isInjected = (flags & LLKHF_INJECTED) != 0;

                // Swallow all physical keyboard input while a cheat is being typed,
                // while letting our own SendInput (LLKHF_INJECTED) pass through.
                if (BlockPhysicalKeyboard && !isInjected)
                {
                    return (IntPtr)1;
                }

                int msg = wParam.ToInt32();
                int vkCode = Marshal.ReadInt32(lParam);

                if (vkCode == VK_INSERT && !BlockPhysicalKeyboard)
                {
                    if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                    {
                        if (!_insertDown)
                        {
                            _insertDown = true;
                            HotkeyPressed?.Invoke();
                        }
                    }
                    else
                    {
                        _insertDown = false;
                    }

                    // Swallow Insert completely. The handler moves the foreground window to
                    // the menu, so forwarding this key would deliver the same key-down to the
                    // freshly opened menu, whose PreviewKeyDown treats Insert as "close" —
                    // the menu would close the instant it opened.
                    return (IntPtr)1;
                }
            }

            return CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            BlockPhysicalKeyboard = false;
            if (_hookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookId);
                _hookId = IntPtr.Zero;
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);
    }
}
