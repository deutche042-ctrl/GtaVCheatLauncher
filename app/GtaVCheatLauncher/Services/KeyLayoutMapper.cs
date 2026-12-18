namespace GtaVCheatLauncher.Services
{
    /// <summary>
    /// Maps physical key scan codes to US-QWERTY characters without consulting the active
    /// Windows keyboard layout. The in-game overlay receives raw key events through a
    /// low-level hook; using the scan code means search and navigation work identically
    /// whether the user's active layout is English, Arabic, or any other layout.
    /// </summary>
    internal static class KeyLayoutMapper
    {
        internal static char? CharFromKey(int vkCode, ushort scanCode, bool shift)
        {
            // Numpad digits are identified by their virtual-key code because their scan
            // codes overlap with Home/End/PageUp/PageDown when NumLock is off.
            if (vkCode >= 0x60 && vkCode <= 0x69)
            {
                return (char)('0' + (vkCode - 0x60));
            }

            if (TryCharFromScanCode(scanCode, shift, out char mapped))
            {
                return mapped;
            }

            // Last-resort fallback when a hook event has no usable scan code.
            return CharFromVirtualKey(vkCode, shift);
        }

        internal static bool TryCharFromScanCode(ushort scanCode, bool shift, out char result)
        {
            switch (scanCode)
            {
                // Number row
                case 0x02: result = shift ? '!' : '1'; return true;
                case 0x03: result = shift ? '@' : '2'; return true;
                case 0x04: result = shift ? '#' : '3'; return true;
                case 0x05: result = shift ? '$' : '4'; return true;
                case 0x06: result = shift ? '%' : '5'; return true;
                case 0x07: result = shift ? '^' : '6'; return true;
                case 0x08: result = shift ? '&' : '7'; return true;
                case 0x09: result = shift ? '*' : '8'; return true;
                case 0x0A: result = shift ? '(' : '9'; return true;
                case 0x0B: result = shift ? ')' : '0'; return true;
                case 0x0C: result = shift ? '_' : '-'; return true;
                case 0x0D: result = shift ? '+' : '='; return true;

                // Top row
                case 0x10: result = Letter('Q', shift); return true;
                case 0x11: result = Letter('W', shift); return true;
                case 0x12: result = Letter('E', shift); return true;
                case 0x13: result = Letter('R', shift); return true;
                case 0x14: result = Letter('T', shift); return true;
                case 0x15: result = Letter('Y', shift); return true;
                case 0x16: result = Letter('U', shift); return true;
                case 0x17: result = Letter('I', shift); return true;
                case 0x18: result = Letter('O', shift); return true;
                case 0x19: result = Letter('P', shift); return true;
                case 0x1A: result = shift ? '{' : '['; return true;
                case 0x1B: result = shift ? '}' : ']'; return true;

                // Home row
                case 0x1E: result = Letter('A', shift); return true;
                case 0x1F: result = Letter('S', shift); return true;
                case 0x20: result = Letter('D', shift); return true;
                case 0x21: result = Letter('F', shift); return true;
                case 0x22: result = Letter('G', shift); return true;
                case 0x23: result = Letter('H', shift); return true;
                case 0x24: result = Letter('J', shift); return true;
                case 0x25: result = Letter('K', shift); return true;
                case 0x26: result = Letter('L', shift); return true;
                case 0x27: result = shift ? ':' : ';'; return true;
                case 0x28: result = shift ? '"' : '\''; return true;
                case 0x29: result = shift ? '~' : '`'; return true;
                case 0x2B: result = shift ? '|' : '\\'; return true;

                // Bottom row
                case 0x2C: result = Letter('Z', shift); return true;
                case 0x2D: result = Letter('X', shift); return true;
                case 0x2E: result = Letter('C', shift); return true;
                case 0x2F: result = Letter('V', shift); return true;
                case 0x30: result = Letter('B', shift); return true;
                case 0x31: result = Letter('N', shift); return true;
                case 0x32: result = Letter('M', shift); return true;
                case 0x33: result = shift ? '<' : ','; return true;
                case 0x34: result = shift ? '>' : '.'; return true;
                case 0x35: result = shift ? '?' : '/'; return true;
                case 0x39: result = ' '; return true;

                default:
                    result = '\0';
                    return false;
            }
        }

        private static char Letter(char upper, bool shift)
        {
            return shift ? upper : char.ToLowerInvariant(upper);
        }

        private static char? CharFromVirtualKey(int vkCode, bool shift)
        {
            if (vkCode >= 0x41 && vkCode <= 0x5A)
            {
                char letter = (char)vkCode;
                return shift ? letter : char.ToLowerInvariant(letter);
            }

            if (vkCode >= 0x30 && vkCode <= 0x39)
            {
                const string shiftedDigits = ")!@#$%^&*(";
                return shift
                    ? shiftedDigits[vkCode - 0x30]
                    : (char)('0' + (vkCode - 0x30));
            }

            switch (vkCode)
            {
                case 0x20: return ' ';
                case 0xBD: return shift ? '_' : '-';
                case 0xBB: return shift ? '+' : '=';
                case 0xDB: return shift ? '{' : '[';
                case 0xDD: return shift ? '}' : ']';
                case 0xDC: return shift ? '|' : '\\';
                case 0xBA: return shift ? ':' : ';';
                case 0xDE: return shift ? '"' : '\'';
                case 0xBC: return shift ? '<' : ',';
                case 0xBE: return shift ? '>' : '.';
                case 0xBF: return shift ? '?' : '/';
                case 0xC0: return shift ? '~' : '`';
                default: return null;
            }
        }
    }
}
