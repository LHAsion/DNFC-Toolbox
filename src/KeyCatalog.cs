using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dnfclf
{
    public sealed class KeySpec
    {
        public string Code { get; private set; }
        public string Label { get; private set; }
        public int Vk { get; private set; }
        public int Scan { get; private set; }
        public bool Extended { get; private set; }

        public KeySpec(string code, string label, int vk, int scan, bool extended)
        {
            Code = code;
            Label = label;
            Vk = vk;
            Scan = scan;
            Extended = extended;
        }

        public bool MatchesPhysical(int vk, int scan, bool extended)
        {
            if (vk != Vk)
                return false;
            if (Extended != extended)
                return false;
            return Scan == scan || Vk == 0;
        }
    }

    public static class KeyCatalog
    {
        private static readonly List<KeySpec> Specs = new List<KeySpec>();
        private static readonly Dictionary<string, KeySpec> ByCode = new Dictionary<string, KeySpec>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<int, KeySpec> ByVk = new Dictionary<int, KeySpec>();

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint code, uint mapType);

        static KeyCatalog()
        {
            Add("KeyA", "A", 0x41, 0x1e, false);
            Add("KeyB", "B", 0x42, 0x30, false);
            Add("KeyC", "C", 0x43, 0x2e, false);
            Add("KeyD", "D", 0x44, 0x20, false);
            Add("KeyE", "E", 0x45, 0x12, false);
            Add("KeyF", "F", 0x46, 0x21, false);
            Add("KeyG", "G", 0x47, 0x22, false);
            Add("KeyH", "H", 0x48, 0x23, false);
            Add("KeyI", "I", 0x49, 0x17, false);
            Add("KeyJ", "J", 0x4a, 0x24, false);
            Add("KeyK", "K", 0x4b, 0x25, false);
            Add("KeyL", "L", 0x4c, 0x26, false);
            Add("KeyM", "M", 0x4d, 0x32, false);
            Add("KeyN", "N", 0x4e, 0x31, false);
            Add("KeyO", "O", 0x4f, 0x18, false);
            Add("KeyP", "P", 0x50, 0x19, false);
            Add("KeyQ", "Q", 0x51, 0x10, false);
            Add("KeyR", "R", 0x52, 0x13, false);
            Add("KeyS", "S", 0x53, 0x1f, false);
            Add("KeyT", "T", 0x54, 0x14, false);
            Add("KeyU", "U", 0x55, 0x16, false);
            Add("KeyV", "V", 0x56, 0x2f, false);
            Add("KeyW", "W", 0x57, 0x11, false);
            Add("KeyX", "X", 0x58, 0x2d, false);
            Add("KeyY", "Y", 0x59, 0x15, false);
            Add("KeyZ", "Z", 0x5a, 0x2c, false);

            Add("Digit0", "0", 0x30, 0x0b, false);
            Add("Digit1", "1", 0x31, 0x02, false);
            Add("Digit2", "2", 0x32, 0x03, false);
            Add("Digit3", "3", 0x33, 0x04, false);
            Add("Digit4", "4", 0x34, 0x05, false);
            Add("Digit5", "5", 0x35, 0x06, false);
            Add("Digit6", "6", 0x36, 0x07, false);
            Add("Digit7", "7", 0x37, 0x08, false);
            Add("Digit8", "8", 0x38, 0x09, false);
            Add("Digit9", "9", 0x39, 0x0a, false);

            Add("Numpad0", "Num 0", 0x60, 0x52, false);
            Add("Numpad1", "Num 1", 0x61, 0x4f, false);
            Add("Numpad2", "Num 2", 0x62, 0x50, false);
            Add("Numpad3", "Num 3", 0x63, 0x51, false);
            Add("Numpad4", "Num 4", 0x64, 0x4b, false);
            Add("Numpad5", "Num 5", 0x65, 0x4c, false);
            Add("Numpad6", "Num 6", 0x66, 0x4d, false);
            Add("Numpad7", "Num 7", 0x67, 0x47, false);
            Add("Numpad8", "Num 8", 0x68, 0x48, false);
            Add("Numpad9", "Num 9", 0x69, 0x49, false);
            Add("NumpadMultiply", "Num *", 0x6a, 0x37, false);
            Add("NumpadAdd", "Num +", 0x6b, 0x4e, false);
            Add("NumpadSubtract", "Num -", 0x6d, 0x4a, false);
            Add("NumpadDecimal", "Num .", 0x6e, 0x53, false);
            Add("NumpadDivide", "Num /", 0x6f, 0x35, true);

            Add("F1", "F1", 0x70, 0x3b, false);
            Add("F2", "F2", 0x71, 0x3c, false);
            Add("F3", "F3", 0x72, 0x3d, false);
            Add("F4", "F4", 0x73, 0x3e, false);
            Add("F5", "F5", 0x74, 0x3f, false);
            Add("F6", "F6", 0x75, 0x40, false);
            Add("F7", "F7", 0x76, 0x41, false);
            Add("F8", "F8", 0x77, 0x42, false);
            Add("F9", "F9", 0x78, 0x43, false);
            Add("F10", "F10", 0x79, 0x44, false);
            Add("F11", "F11", 0x7a, 0x57, false);
            Add("F12", "F12", 0x7b, 0x58, false);

            Add("Space", "Space", 0x20, 0x39, false);
            Add("Tab", "Tab", 0x09, 0x0f, false);
            Add("Enter", "Enter", 0x0d, 0x1c, false);
            Add("Backspace", "Backspace", 0x08, 0x0e, false);
            Add("Backquote", "`", 0xc0, 0x29, false);
            Add("Minus", "-", 0xbd, 0x0c, false);
            Add("Equal", "=", 0xbb, 0x0d, false);
            Add("BracketLeft", "[", 0xdb, 0x1a, false);
            Add("BracketRight", "]", 0xdd, 0x1b, false);
            Add("Backslash", "\\", 0xdc, 0x2b, false);
            Add("Semicolon", ";", 0xba, 0x27, false);
            Add("Quote", "'", 0xde, 0x28, false);
            Add("Comma", ",", 0xbc, 0x33, false);
            Add("Period", ".", 0xbe, 0x34, false);
            Add("Slash", "/", 0xbf, 0x35, false);

            Add("Insert", "Insert", 0x2d, 0x52, true);
            Add("Delete", "Delete", 0x2e, 0x53, true);
            Add("Home", "Home", 0x24, 0x47, true);
            Add("End", "End", 0x23, 0x4f, true);
            Add("PageUp", "PageUp", 0x21, 0x49, true);
            Add("PageDown", "PageDown", 0x22, 0x51, true);
            Add("ArrowUp", "↑", 0x26, 0x48, true);
            Add("ArrowDown", "↓", 0x28, 0x50, true);
            Add("ArrowLeft", "←", 0x25, 0x4b, true);
            Add("ArrowRight", "→", 0x27, 0x4d, true);
        }

        public static IEnumerable<KeySpec> All
        {
            get { return Specs; }
        }

        private static void Add(string code, string label, int vk, int scan, bool extended)
        {
            KeySpec spec = new KeySpec(code, label, vk, scan, extended);
            Specs.Add(spec);
            ByCode[code] = spec;
            if (!ByVk.ContainsKey(vk))
                ByVk[vk] = spec;
        }

        public static bool TryGet(string code, out KeySpec spec)
        {
            if (string.IsNullOrEmpty(code))
            {
                spec = null;
                return false;
            }
            return ByCode.TryGetValue(code, out spec);
        }

        public static KeySpec GetOrDefault(string code)
        {
            KeySpec spec;
            if (TryGet(code, out spec))
                return spec;
            return ByCode["KeyX"];
        }

        public static KeySpec FromWinFormsKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            int vk = (int)key;
            if (IsModifier(key))
                return null;
            if (vk <= 0 || vk > 254)
                return null;

            KeySpec known;
            if (ByVk.TryGetValue(vk, out known))
                return known;

            uint mapped = MapVirtualKey((uint)vk, 4);
            int scan = (int)(mapped & 0xff);
            bool extended = (mapped & 0xe000) == 0xe000 || IsExtendedVirtualKey(vk);
            string code = "Vk" + vk.ToString("X2");
            KeySpec dynamicSpec = new KeySpec(code, FriendlyName(key, vk), vk, scan, extended);
            ByCode[code] = dynamicSpec;
            return dynamicSpec;
        }

        private static bool IsModifier(Keys key)
        {
            return key == Keys.ShiftKey || key == Keys.LShiftKey || key == Keys.RShiftKey ||
                   key == Keys.ControlKey || key == Keys.LControlKey || key == Keys.RControlKey ||
                   key == Keys.Menu || key == Keys.LMenu || key == Keys.RMenu ||
                   key == Keys.LWin || key == Keys.RWin;
        }

        private static bool IsExtendedVirtualKey(int vk)
        {
            switch (vk)
            {
                case 0x21:
                case 0x22:
                case 0x23:
                case 0x24:
                case 0x25:
                case 0x26:
                case 0x27:
                case 0x28:
                case 0x2d:
                case 0x2e:
                case 0x6f:
                case 0x90:
                case 0xa3:
                case 0xa5:
                    return true;
                default:
                    return false;
            }
        }

        private static string FriendlyName(Keys key, int vk)
        {
            string name = key.ToString();
            if (!string.IsNullOrEmpty(name) && name != vk.ToString())
                return name;
            return "VK " + vk.ToString("X2");
        }
    }
}
