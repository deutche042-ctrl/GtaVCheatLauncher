using System;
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
        private const int SW_SHOW = 5;
        private const int GW_OWNER = 4;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const int KeyHoldMs = 32;
        private const int KeyReleaseGapMs = 12;
        private const int CharacterGapMs = 22;
        private const int MinConsoleDelayMs = 150;
        private const int MaxConsoleDelayMs = 600;

        private static readonly string[] GtaProcessNames = { "GTA5", "GTA5_Enhanced" };

        private readonly SemaphoreSlim _sendGate = new SemaphoreSlim(1, 1);
        private Action<bool>? _setKeyboardBlocked;

        public string? LastFailureMessage { get; private set; }

        public void SetKeyboardBlocker(Action<bool> setKeyboardBlocked)
        {
            _setKeyboardBlocked = setKeyboardBlocked;
        }

        public static IntPtr FindGtaWindow()
        {
            foreach (string name in GtaProcessNames)
            {
                Process[] processes;
                try
                {
                    processes = Process.GetProcessesByName(name);
                }
                catch
                {
                    continue;
                }

                try
                {
                    foreach (Process process in processes)
                    {
                        try
                        {
                            IntPtr hwnd = GetMainWindowHandle(process);
                            if (hwnd != IntPtr.Zero)
                            {
                                return hwnd;
                            }
                        }
                        catch
                        {
                            // The process may have exited between enumeration and inspection.
                        }
                    }
                }
                finally
                {
                    foreach (Process process in processes)
                    {
                        process.Dispose();
                    }
                }
            }

            // Process-name lookup failed (renamed executable or unusual launch context).
            // Fall back to the game's top-level window class/title.
            return FindGtaWindowByEnumeration();
        }

        private static bool IsGtaProcessRunning()
        {
            foreach (string name in GtaProcessNames)
            {
                try
                {
                    Process[] processes = Process.GetProcessesByName(name);
                    bool any = processes.Length > 0;
                    foreach (Process process in processes)
                    {
                        process.Dispose();
                    }

                    if (any) return true;
                }
                catch
                {
                    // Ignore and try the next process name.
                }
            }

            return false;
        }

        private static IntPtr FindGtaWindowByEnumeration()
        {
            IntPtr bestHandle = IntPtr.Zero;
            long bestArea = 0;
            int ownPid = Environment.ProcessId;

            EnumWindowsProc callback = (candidate, _) =>
            {
                if (!IsWindowVisible(candidate)) return true;
                if (GetWindow(candidate, GW_OWNER) != IntPtr.Zero) return true;

                GetWindowThreadProcessId(candidate, out uint pid);
                if ((int)pid == ownPid) return true;

                string className = GetClassNameString(candidate);
                string title = GetWindowTitle(candidate);

                bool isGtaWindow = className.Equals("grcWindow", StringComparison.OrdinalIgnoreCase) ||
                                   title.StartsWith("Grand Theft Auto V", StringComparison.OrdinalIgnoreCase);
                if (!isGtaWindow) return true;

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

        public static Process? FindGtaProcess()
        {
            foreach (string name in GtaProcessNames)
            {
                Process[] processes;
                try
                {
                    processes = Process.GetProcessesByName(name);
                }
                catch
                {
                    continue;
                }

                Process? found = null;
                foreach (Process process in processes)
                {
                    if (found == null)
                    {
                        try
                        {
                            if (GetMainWindowHandle(process) != IntPtr.Zero)
                            {
                                found = process;
                                continue;
                            }
                        }
                        catch
                        {
                            // Ignore and dispose below.
                        }
                    }

                    process.Dispose();
                }

                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        public static bool IsGtaRunning()
        {
            return FindGtaWindow() != IntPtr.Zero;
        }

        private static IntPtr GetMainWindowHandle(Process process)
        {
            process.Refresh();
            IntPtr hwnd = process.MainWindowHandle;
            if (hwnd != IntPtr.Zero && IsWindow(hwnd) && IsWindowVisible(hwnd))
            {
                return hwnd;
            }

            // Fallback: Process.MainWindowHandle can be zero for some launch contexts.
            // Pick the largest top-level visible unowned window owned by the game process.
            IntPtr bestHandle = IntPtr.Zero;
            long bestArea = 0;
            uint targetPid = (uint)process.Id;

            EnumWindowsProc callback = (candidate, _) =>
            {
                GetWindowThreadProcessId(candidate, out uint pid);
                if (pid != targetPid) return true;
                if (!IsWindowVisible(candidate)) return true;
                if (GetWindow(candidate, GW_OWNER) != IntPtr.Zero) return true;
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

        /// <summary>
        /// Types a cheat code into GTA V. Calls are serialized so a manual activation and an
        /// auto-renew can never interleave scan codes. Returns false with a user-facing reason
        /// in <see cref="LastFailureMessage"/> when nothing (or only a partial prefix) was sent.
        /// </summary>
        public async Task<bool> SendCheatCodeAsync(string code, int delayAfterConsoleMs, bool forceEnglishLayout = true)
        {
            LastFailureMessage = null;
            await _sendGate.WaitAsync().ConfigureAwait(true);

            bool blocked = false;
            IntPtr layoutWindow = IntPtr.Zero;
            IntPtr previousLayout = IntPtr.Zero;
            bool layoutSwitched = false;
            try
            {
                string normalized = (code ?? string.Empty).Trim().ToUpperInvariant();
                if (normalized.Length == 0)
                {
                    LastFailureMessage = "Cheat code is empty";
                    return false;
                }

                IntPtr hwnd = FindGtaWindow();
                if (hwnd == IntPtr.Zero && IsGtaProcessRunning())
                {
                    // The game process exists but its main window is still being created
                    // (loading screens). Give it a short chance instead of failing instantly.
                    for (int attempt = 0; attempt < 12 && hwnd == IntPtr.Zero; attempt++)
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

                CrashLog.Write("input: sending " + normalized + " to hwnd=0x" +
                               hwnd.ToInt64().ToString("X") + " (" + GetWindowTitle(hwnd) + ")");

                if (IsIconic(hwnd))
                {
                    ShowWindow(hwnd, SW_RESTORE);
                    await Task.Delay(150).ConfigureAwait(true);
                }

                if (!await EnsureForegroundAsync(hwnd, 500).ConfigureAwait(true))
                {
                    LastFailureMessage = "Could not bring GTA V to the foreground";
                    return false;
                }

                if (forceEnglishLayout)
                {
                    var layout = await KeyboardLayoutService
                        .EnsureEnglishUsLayoutAsync(hwnd, TimeSpan.FromMilliseconds(900))
                        .ConfigureAwait(true);

                    layoutWindow = hwnd;
                    previousLayout = layout.PreviousLayout;
                    if (layout.Success)
                    {
                        layoutSwitched = true;
                        await Task.Delay(70).ConfigureAwait(true);

                        if (!await EnsureForegroundAsync(hwnd, 350).ConfigureAwait(true))
                        {
                            LastFailureMessage = "GTA V lost the foreground while switching keyboard layout";
                            return false;
                        }
                    }
                    else
                    {
                        // The layout switch is a best-effort helper, never a gate: some
                        // Windows/game combinations refuse every switch method, and GTA V
                        // still accepts physical scan codes. Keep typing instead of
                        // showing FAILED / NOT SENT without sending a single key.
                        CrashLog.Write("input: English layout switch failed, continuing with scan codes (" +
                                       (layout.Error ?? "unknown error") + ")");
                    }
                }

                _setKeyboardBlocked?.Invoke(true);
                blocked = true;

                if (GetForegroundWindow() != hwnd)
                {
                    LastFailureMessage = "GTA V lost the foreground before typing";
                    return false;
                }

                // Open the in-game cheat console (~ key, scan code 0x29).
                TapResult tildeResult = await TapScanCodeAsync(hwnd, Win32Input.ScanCodeTilde, shift: false).ConfigureAwait(true);
                if (tildeResult != TapResult.Ok)
                {
                    LastFailureMessage = DescribeTapFailure(tildeResult, "opening the cheat console");
                    return false;
                }

                // Configurable pause so the console is fully on screen before typing.
                int consoleDelay = Math.Clamp(delayAfterConsoleMs, MinConsoleDelayMs, MaxConsoleDelayMs);
                await Task.Delay(consoleDelay).ConfigureAwait(true);

                // Type the code with hardware scan codes (Shift held for letters). GTA V reads
                // raw keyboard scan codes: KEYEVENTF_UNICODE characters are delivered as
                // VK_PACKET and are ignored by the game's input layer. Each key is held for
                // KeyHoldMs so a frame-sampled game input loop cannot miss a 0 ms down+up pair.
                foreach (char c in normalized)
                {
                    if (!TryGetScanCode(c, out ushort scanCode))
                    {
                        continue;
                    }

                    if (GetForegroundWindow() != hwnd)
                    {
                        LastFailureMessage = "GTA V lost the foreground while typing";
                        return false;
                    }

                    bool shift = c >= 'A' && c <= 'Z';
                    TapResult keyResult = await TapScanCodeAsync(hwnd, scanCode, shift).ConfigureAwait(true);
                    if (keyResult != TapResult.Ok)
                    {
                        LastFailureMessage = DescribeTapFailure(keyResult, "typing " + c);
                        return false;
                    }

                    await Task.Delay(CharacterGapMs).ConfigureAwait(true);
                }

                // Small pause, then submit with Enter.
                await Task.Delay(30).ConfigureAwait(true);
                if (GetForegroundWindow() != hwnd)
                {
                    LastFailureMessage = "GTA V lost the foreground while typing";
                    return false;
                }

                TapResult enterResult = await TapScanCodeAsync(hwnd, Win32Input.ScanCodeEnter, shift: false).ConfigureAwait(true);
                if (enterResult != TapResult.Ok)
                {
                    LastFailureMessage = DescribeTapFailure(enterResult, "submitting the cheat");
                    return false;
                }

                // Let the game consume the final key before the layout is restored.
                await Task.Delay(120).ConfigureAwait(true);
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
                // Restore the player's own layout (for example Arabic) after typing, even if
                // the cheat failed half-way. GTA only needs en-US while scan codes are sent.
                if (layoutSwitched)
                {
                    try
                    {
                        KeyboardLayoutService.RestoreLayout(layoutWindow, previousLayout);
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

        private static async Task<bool> EnsureForegroundAsync(IntPtr hwnd, int timeoutMs)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;

            if (GetForegroundWindow() == hwnd && !IsIconic(hwnd)) return true;

            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            int attempt = 0;

            while (DateTime.UtcNow < deadline)
            {
                if (IsIconic(hwnd))
                {
                    ShowWindow(hwnd, SW_RESTORE);
                    await Task.Delay(80).ConfigureAwait(true);
                }

                bool allowAltTap = attempt >= 2;
                if (TrySetForeground(hwnd, allowAltTap))
                {
                    return true;
                }

                attempt++;
                await Task.Delay(45).ConfigureAwait(true);

                if (GetForegroundWindow() == hwnd) return true;
            }

            return GetForegroundWindow() == hwnd;
        }

        private static bool TrySetForeground(IntPtr target, bool allowAltTap)
        {
            if (target == IntPtr.Zero || !IsWindow(target)) return false;

            uint targetThread = GetWindowThreadProcessId(target, out _);
            uint currentThread = GetCurrentThreadId();
            IntPtr foreground = GetForegroundWindow();
            uint foregroundThread = foreground != IntPtr.Zero
                ? GetWindowThreadProcessId(foreground, out _)
                : 0;

            bool attachedForeground = false;
            bool attachedTarget = false;
            try
            {
                if (foregroundThread != 0 && foregroundThread != currentThread)
                {
                    attachedForeground = AttachThreadInput(currentThread, foregroundThread, true);
                }

                if (targetThread != 0 && targetThread != currentThread)
                {
                    attachedTarget = AttachThreadInput(currentThread, targetThread, true);
                }

                BringWindowToTop(target);
                SetForegroundWindow(target);
                SetWindowPos(target, IntPtr.Zero, 0, 0, 0, 0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);

                if (GetForegroundWindow() == target)
                {
                    return true;
                }

                if (allowAltTap)
                {
                    // A synthetic Alt tap grants this process permission to call
                    // SetForegroundWindow for a background window.
                    Win32Input.SendScan(Win32Input.ScanCodeLAlt, keyUp: false);
                    Win32Input.SendScan(Win32Input.ScanCodeLAlt, keyUp: true);
                    SetForegroundWindow(target);
                }
            }
            finally
            {
                if (attachedTarget)
                {
                    AttachThreadInput(currentThread, targetThread, false);
                }

                if (attachedForeground)
                {
                    AttachThreadInput(currentThread, foregroundThread, false);
                }
            }

            return GetForegroundWindow() == target;
        }

        private enum TapResult
        {
            Ok,
            ForegroundLost,
            InputBlocked
        }

        private static string DescribeTapFailure(TapResult result, string stage)
        {
            if (result == TapResult.ForegroundLost)
            {
                CrashLog.Write("input: foreground lost while " + stage);
                return "GTA V lost the foreground while typing";
            }

            int error = Win32Input.LastError;
            CrashLog.Write("input: SendInput failed while " + stage + " (win32 error=" + error + ")");
            return error == 5
                ? "Windows blocked keyboard input — run the launcher as administrator"
                : "Windows blocked keyboard input (error " + error + ") — run the launcher as administrator";
        }

        private static async Task<TapResult> TapScanCodeAsync(IntPtr targetHwnd, ushort scanCode, bool shift)
        {
            if (GetForegroundWindow() != targetHwnd)
            {
                return TapResult.ForegroundLost;
            }

            if (!shift)
            {
                if (!Win32Input.SendScan(scanCode, keyUp: false)) return TapResult.InputBlocked;
                await Task.Delay(KeyHoldMs).ConfigureAwait(true);
                if (!Win32Input.SendScan(scanCode, keyUp: true)) return TapResult.InputBlocked;
                await Task.Delay(KeyReleaseGapMs).ConfigureAwait(true);
                return TapResult.Ok;
            }

            if (!Win32Input.SendScan(Win32Input.ScanCodeLShift, keyUp: false)) return TapResult.InputBlocked;
            try
            {
                if (!Win32Input.SendScan(scanCode, keyUp: false)) return TapResult.InputBlocked;
                await Task.Delay(KeyHoldMs).ConfigureAwait(true);
                if (!Win32Input.SendScan(scanCode, keyUp: true)) return TapResult.InputBlocked;
            }
            finally
            {
                Win32Input.SendScan(Win32Input.ScanCodeLShift, keyUp: true);
            }

            await Task.Delay(KeyReleaseGapMs).ConfigureAwait(true);
            return TapResult.Ok;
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
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, int uCmd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
    }
}
