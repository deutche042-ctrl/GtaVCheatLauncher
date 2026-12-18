using System;
using System.Runtime.InteropServices;

namespace GtaVCheatLauncher.Services
{
    /// <summary>
    /// One low-level keyboard hook installed on the WPF UI thread (the proven 1.2.0 design):
    /// it toggles the menu on Insert and swallows physical keys while a cheat is being typed.
    /// The callback only posts to the dispatcher and never shows a window or waits, so Windows
    /// cannot time it out; injected keys (our own SendInput) pass straight through.
    /// </summary>
    public sealed class GlobalHotkeyService : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;
        private const int VK_INSERT = 0x2D;
        private const uint LLKHF_INJECTED = 0x10;

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        private readonly LowLevelKeyboardProc _hookProc;
        private IntPtr _hookId = IntPtr.Zero;
        private bool _insertDown;

        public volatile bool BlockPhysicalKeyboard;

        public event Action? HotkeyPressed;

        public GlobalHotkeyService(IntPtr _unusedHwnd)
        {
            _hookProc = HookCallback;
            _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, GetModuleHandle(null), 0);
            if (_hookId == IntPtr.Zero)
            {
                CrashLog.Write("SetWindowsHookEx(WH_KEYBOARD_LL) failed: " + Marshal.GetLastWin32Error());
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                try
                {
                    int flags = Marshal.ReadInt32(lParam, 8);
                    bool isInjected = (flags & LLKHF_INJECTED) != 0;

                    if (isInjected)
                    {
                        return CallNextHookEx(_hookId, nCode, wParam, lParam);
                    }

                    int msg = wParam.ToInt32();
                    bool isDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
                    bool isUp = msg == WM_KEYUP || msg == WM_SYSKEYUP;

                    if (BlockPhysicalKeyboard)
                    {
                        if (isUp) _insertDown = false;
                        return (IntPtr)1;
                    }

                    int vkCode = Marshal.ReadInt32(lParam);
                    if (vkCode == VK_INSERT)
                    {
                        if (isDown)
                        {
                            if (!_insertDown)
                            {
                                _insertDown = true;
                                // The app handler posts with Dispatcher.BeginInvoke; the hook
                                // thread never touches WPF APIs directly.
                                HotkeyPressed?.Invoke();
                            }
                        }
                        else if (isUp)
                        {
                            _insertDown = false;
                        }

                        // Swallow Insert so the game never sees it and a freshly opened
                        // menu does not receive the same key-down.
                        return (IntPtr)1;
                    }
                }
                catch
                {
                    // A managed exception must never escape a native hook callback.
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
