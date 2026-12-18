using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace GtaVCheatLauncher.Services
{
    /// <summary>
    /// Reliable global Insert hotkey + menu key capture.
    ///
    /// The low-level keyboard hook runs on its own message-loop thread. Windows silently
    /// removes WH_KEYBOARD_LL hooks whose callback exceeds LowLevelHooksTimeout, and the UI
    /// thread can stall (file I/O, layout, message boxes), so the hook must never depend on
    /// the WPF dispatcher being responsive. A GetAsyncKeyState polling watchdog covers the
    /// Insert hotkey even if the hook is removed or fails to install. While the menu is
    /// visible, key events are captured here and routed to the window as a non-activating
    /// overlay, so the menu does not depend on winning a foreground-activation race.
    /// </summary>
    public sealed class GlobalHotkeyService : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;
        private const int VK_INSERT = 0x2D;
        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;
        private const int VK_CAPITAL = 0x14;
        private const int VK_ESCAPE = 0x1B;
        private const int VK_TAB = 0x09;
        private const int VK_LWIN = 0x5B;
        private const int VK_RWIN = 0x5C;
        private const uint LLKHF_INJECTED = 0x10;
        private const uint LLKHF_LOWER_IL_INJECTED = 0x02;
        private const uint WM_APP_REHOOK = 0x8001;
        private const uint WM_APP_STOP = 0x8002;
        private const uint PM_NOREMOVE = 0x0000;
        private const uint POLL_INTERVAL_MS = 12;
        private const int REHOOK_INTERVAL_MS = 30000;

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        private readonly LowLevelKeyboardProc _hookProc;
        private readonly object _eventGate = new object();
        private readonly HashSet<int> _downKeys = new HashSet<int>();
        private readonly ManualResetEventSlim _hookReady = new ManualResetEventSlim(false);

        private Thread? _hookThread;
        private Thread? _pollThread;
        private Timer? _maintenanceTimer;

        private IntPtr _hookId = IntPtr.Zero;
        private volatile int _hookThreadId;
        private volatile bool _hookInstalled;
        private volatile bool _stopRequested;
        private volatile bool _disposed;

        private int _insertDown;
        private bool _pollDown;
        private bool _lastInsertDown;

        private volatile bool _menuCaptureEnabled;
        private IntPtr _menuHwnd;
        private IntPtr _allowedForeground;

        public volatile bool BlockPhysicalKeyboard;

        public event Action? HotkeyPressed;

        /// <summary>
        /// Raised on the hook thread when a menu key is captured (vk, scanCode, shift, ctrl, alt).
        /// The scan code lets the overlay map physical keys with the fixed US layout, so typing
        /// and navigation behave the same on Arabic and English keyboard layouts.
        /// </summary>
        public event Action<int, int, bool, bool, bool>? MenuKeyPressed;

        public bool IsHookInstalled => _hookInstalled;

        public GlobalHotkeyService(IntPtr _unusedHwnd)
        {
            _hookProc = HookCallback;
            _lastInsertDown = (GetAsyncKeyState(VK_INSERT) & 0x8000) != 0;
            if (_lastInsertDown) Interlocked.Exchange(ref _insertDown, 1);

            _hookThread = new Thread(HookThreadProc)
            {
                IsBackground = true,
                Name = "GTAHotkeyHook"
            };
            _hookThread.Start();
            _hookReady.Wait(1500);

            _pollThread = new Thread(PollThreadProc)
            {
                IsBackground = true,
                Name = "GTAHotkeyPoll"
            };
            _pollThread.Start();

            _maintenanceTimer = new Timer(_ => RequestRehook(), null,
                REHOOK_INTERVAL_MS, REHOOK_INTERVAL_MS);
        }

        /// <summary>
        /// Called when the menu is shown/hidden. While enabled, non-modifier keys are captured
        /// and routed to the menu window when the menu or the window that opened it is in front.
        /// </summary>
        public void SetMenuCapture(bool enabled, IntPtr menuHwnd)
        {
            if (enabled)
            {
                _menuHwnd = menuHwnd;
                _allowedForeground = GetForegroundWindow();
                _menuCaptureEnabled = true;
            }
            else
            {
                _menuCaptureEnabled = false;
                _menuHwnd = IntPtr.Zero;
                _allowedForeground = IntPtr.Zero;
            }
        }

        private void HookThreadProc()
        {
            try
            {
                PeekMessage(out _, IntPtr.Zero, 0, 0, PM_NOREMOVE);
                _hookThreadId = (int)GetCurrentThreadId();
                _hookReady.Set();

                InstallHook();

                while (true)
                {
                    int result = GetMessage(out MSG msg, IntPtr.Zero, 0, 0);
                    if (result == 0 || result == -1) break;

                    if (msg.hwnd == IntPtr.Zero)
                    {
                        if (msg.message == WM_APP_STOP) break;
                        if (msg.message == WM_APP_REHOOK)
                        {
                            ReinstallHook();
                        }
                        continue;
                    }

                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("hotkey hook thread", ex);
            }
            finally
            {
                UninstallHook();
                _hookReady.Set();
            }
        }

        private void PollThreadProc()
        {
            while (!_stopRequested)
            {
                try
                {
                    bool down = (GetAsyncKeyState(VK_INSERT) & 0x8000) != 0;
                    if (down != _pollDown)
                    {
                        _pollDown = down;
                        OnInsertState(down);
                    }
                }
                catch
                {
                    // Polling is best-effort; never let it kill the watchdog thread.
                }

                Thread.Sleep((int)POLL_INTERVAL_MS);
            }
        }

        private void OnInsertState(bool isDown)
        {
            if (isDown)
            {
                if (Interlocked.CompareExchange(ref _insertDown, 1, 0) == 0)
                {
                    _lastInsertDown = true;
                    if (!BlockPhysicalKeyboard)
                    {
                        RaiseHotkeyPressed();
                    }
                }
            }
            else
            {
                _lastInsertDown = false;
                Interlocked.Exchange(ref _insertDown, 0);
            }
        }

        private void RaiseHotkeyPressed()
        {
            Action? handler = HotkeyPressed;
            if (handler == null) return;

            try
            {
                handler();
            }
            catch (Exception ex)
            {
                CrashLog.Write("hotkey handler", ex);
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                try
                {
                    var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    bool isInjected = (info.flags & (LLKHF_INJECTED | LLKHF_LOWER_IL_INJECTED)) != 0;
                    if (isInjected)
                    {
                        return CallNextHookEx(_hookId, nCode, wParam, lParam);
                    }

                    int msg = wParam.ToInt32();
                    bool isDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
                    bool isUp = msg == WM_KEYUP || msg == WM_SYSKEYUP;
                    int vkCode = (int)info.vkCode;

                    // Insert is handled first and always swallowed, even while typing a
                    // cheat or while the menu capture is active. Updating the shared down
                    // state on key-up prevents a release swallowed during blocking from
                    // leaving the next press stuck.
                    if (vkCode == VK_INSERT)
                    {
                        if (isDown) OnInsertState(true);
                        else if (isUp) OnInsertState(false);
                        return (IntPtr)1;
                    }

                    // Swallow all physical keyboard input while a cheat is being typed,
                    // while letting our own SendInput (LLKHF_INJECTED) pass through.
                    if (BlockPhysicalKeyboard)
                    {
                        if (_downKeys.Count > 0) _downKeys.Clear();
                        return (IntPtr)1;
                    }

                    if (_menuCaptureEnabled && IsCaptureForeground())
                    {
                        if (ShouldPassThrough(vkCode))
                        {
                            return CallNextHookEx(_hookId, nCode, wParam, lParam);
                        }

                        if (isDown)
                        {
                            // Suppress auto-repeat, but still swallow the key event.
                            if (_downKeys.Add(vkCode))
                            {
                                RaiseMenuKeyPressed(vkCode, (int)info.scanCode);
                            }
                        }
                        else if (isUp)
                        {
                            _downKeys.Remove(vkCode);
                        }

                        return (IntPtr)1;
                    }
                    else if (_downKeys.Count > 0 && isUp)
                    {
                        _downKeys.Remove(vkCode);
                    }
                }
                catch (Exception ex)
                {
                    CrashLog.Write("hook callback", ex);
                }
            }

            return CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        private bool IsCaptureForeground()
        {
            IntPtr foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero) return false;
            return foreground == _menuHwnd || foreground == _allowedForeground;
        }

        private static bool ShouldPassThrough(int vkCode)
        {
            switch (vkCode)
            {
                case VK_SHIFT:
                case VK_CONTROL:
                case VK_MENU:
                case VK_LWIN:
                case VK_RWIN:
                case VK_CAPITAL:
                case 0xA0: // VK_LSHIFT
                case 0xA1: // VK_RSHIFT
                case 0xA2: // VK_LCONTROL
                case 0xA3: // VK_RCONTROL
                case 0xA4: // VK_LMENU
                case 0xA5: // VK_RMENU
                    return true;
            }

            if ((GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 ||
                (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0)
            {
                return true;
            }

            if (vkCode == VK_TAB &&
                ((GetAsyncKeyState(VK_MENU) & 0x8000) != 0 ||
                 (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0))
            {
                return true;
            }

            if (vkCode == VK_ESCAPE && (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0)
            {
                return true;
            }

            return false;
        }

        private void RaiseMenuKeyPressed(int vkCode, int scanCode)
        {
            Action<int, int, bool, bool, bool>? handler = MenuKeyPressed;
            if (handler == null) return;

            bool shift = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
            bool ctrl = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
            bool alt = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;

            try
            {
                handler(vkCode, scanCode, shift, ctrl, alt);
            }
            catch (Exception ex)
            {
                CrashLog.Write("menu key handler", ex);
            }
        }

        private void InstallHook()
        {
            if (_hookId != IntPtr.Zero) return;

            IntPtr moduleHandle = GetModuleHandle(null);
            _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, moduleHandle, 0);
            if (_hookId == IntPtr.Zero)
            {
                _hookInstalled = false;
                CrashLog.Write("SetWindowsHookEx(WH_KEYBOARD_LL) failed: " + Marshal.GetLastWin32Error());
            }
            else
            {
                _hookInstalled = true;
            }
        }

        private void ReinstallHook()
        {
            if (_stopRequested || _disposed) return;

            // The hook may have been silently removed by Windows after a timeout. Reinstalling
            // periodically is cheap (a sub-millisecond gap) and the polling watchdog covers
            // Insert during the gap.
            UninstallHook();
            InstallHook();
        }

        private void UninstallHook()
        {
            if (_hookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookId);
                _hookId = IntPtr.Zero;
            }

            _hookInstalled = false;
        }

        private void RequestRehook()
        {
            if (_stopRequested || _disposed) return;
            int threadId = _hookThreadId;
            if (threadId != 0)
            {
                PostThreadMessage((uint)threadId, WM_APP_REHOOK, IntPtr.Zero, IntPtr.Zero);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposedFlag, 1) != 0) return;

            _disposed = true;
            _stopRequested = true;
            _menuCaptureEnabled = false;

            try { _maintenanceTimer?.Dispose(); } catch { }

            int threadId = _hookThreadId;
            if (threadId != 0)
            {
                PostThreadMessage((uint)threadId, WM_APP_STOP, IntPtr.Zero, IntPtr.Zero);
            }

            try { _hookThread?.Join(1500); } catch { }
            try { _pollThread?.Join(500); } catch { }

            UninstallHook();
            _hookReady.Dispose();
        }

        private int _disposedFlag;

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public UIntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT pt;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr DispatchMessage(ref MSG lpMsg);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostThreadMessage(uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
    }
}
