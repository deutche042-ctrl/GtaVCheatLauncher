using System;
using System.Runtime.InteropServices;

namespace GtaVCheatLauncher.Services
{
    /// <summary>
    /// Minimal SendInput helpers shared by cheat typing and keyboard-layout switching.
    /// All keys are sent as Set-1 hardware scan codes because GTA V ignores VK_PACKET input.
    /// </summary>
    internal static class Win32Input
    {
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_SCANCODE = 0x0008;

        internal const ushort ScanCodeLShift = 0x2A;
        internal const ushort ScanCodeLAlt = 0x38;
        internal const ushort ScanCodeEnter = 0x1C;
        internal const ushort ScanCodeTilde = 0x29;
        internal const ushort VkLWin = 0x5B;
        internal const ushort VkSpace = 0x20;

        internal static int LastError { get; private set; }

        internal static bool SendScan(ushort scanCode, bool keyUp)
        {
            return SendInputs(CreateScanInput(scanCode, keyUp));
        }

        internal static bool SendVirtualKey(ushort vk, bool keyUp)
        {
            return SendInputs(CreateVirtualKeyInput(vk, keyUp));
        }

        private static bool SendInputs(INPUT input)
        {
            var inputs = new INPUT[1];
            inputs[0] = input;
            LastError = 0;
            uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
            if (sent == (uint)inputs.Length)
            {
                return true;
            }

            LastError = Marshal.GetLastWin32Error();
            return false;
        }

        private static INPUT CreateVirtualKeyInput(ushort vk, bool keyUp)
        {
            return new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = vk,
                        wScan = 0,
                        dwFlags = keyUp ? KEYEVENTF_KEYUP : 0,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };
        }

        private static INPUT CreateScanInput(ushort scanCode, bool keyUp)
        {
            return new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = scanCode,
                        dwFlags = KEYEVENTF_SCANCODE | (keyUp ? KEYEVENTF_KEYUP : 0),
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };
        }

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
