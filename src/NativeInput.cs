using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dnfclf
{
    internal static class NativeInput
    {
        public const uint InjectedExtraInfo = 0x574D4B50;

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_SCANCODE = 0x0008;

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Explicit, Size = 32)]
        private struct INPUTUNION
        {
            [FieldOffset(0)]
            public MOUSEINPUT mi;
            [FieldOffset(0)]
            public KEYBDINPUT ki;
            [FieldOffset(0)]
            public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public INPUTUNION u;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        public static int InputStructSizeForDiagnostics
        {
            get { return Marshal.SizeOf(typeof(INPUT)); }
        }

        public static bool SendPulse(KeySpec key)
        {
            INPUT[] inputs = new INPUT[2];
            inputs[0] = BuildInput(key, false);
            inputs[1] = BuildInput(key, true);
            return Send(inputs) == inputs.Length;
        }

        public static bool SendDown(KeySpec key)
        {
            return Send(new INPUT[] { BuildInput(key, false) }) == 1;
        }

        public static bool SendUp(KeySpec key)
        {
            return Send(new INPUT[] { BuildInput(key, true) }) == 1;
        }

        private static uint Send(INPUT[] inputs)
        {
            return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        private static INPUT BuildInput(KeySpec key, bool up)
        {
            INPUT input = new INPUT();
            input.type = INPUT_KEYBOARD;
            input.u.ki.wVk = 0;
            input.u.ki.wScan = (ushort)(key.Scan & 0xff);
            uint flags = KEYEVENTF_SCANCODE;
            if (key.Extended)
                flags |= KEYEVENTF_EXTENDEDKEY;
            if (up)
                flags |= KEYEVENTF_KEYUP;
            input.u.ki.dwFlags = flags;
            input.u.ki.time = 0;
            input.u.ki.dwExtraInfo = new UIntPtr(InjectedExtraInfo);
            return input;
        }
    }

    internal sealed class RawKeyboardWindow : NativeWindow, IDisposable
    {
        private const int WM_INPUT = 0x00ff;
        private const uint RID_INPUT = 0x10000003;
        private const uint RIM_TYPEKEYBOARD = 1;
        private const ushort RI_KEY_BREAK = 0x0001;
        private const ushort RI_KEY_E0 = 0x0002;
        private static readonly IntPtr HWND_MESSAGE = new IntPtr(-3);

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTHEADER
        {
            public uint dwType;
            public uint dwSize;
            public IntPtr hDevice;
            public IntPtr wParam;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWKEYBOARD
        {
            public ushort MakeCode;
            public ushort Flags;
            public ushort Reserved;
            public ushort VKey;
            public uint Message;
            public uint ExtraInformation;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterRawInputDevices(
            RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputData(
            IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

        public event Action<int, int, bool, bool> KeyChanged;

        public bool Register()
        {
            if (Handle == IntPtr.Zero)
            {
                CreateParams cp = new CreateParams();
                cp.Caption = "DNFCLF.RawInput";
                cp.Parent = HWND_MESSAGE;
                CreateHandle(cp);
            }

            RAWINPUTDEVICE[] devices = new RAWINPUTDEVICE[1];
            devices[0].usUsagePage = 0x01;
            devices[0].usUsage = 0x06;
            devices[0].dwFlags = 0x00000100; // RIDEV_INPUTSINK
            devices[0].hwndTarget = Handle;
            bool ok = RegisterRawInputDevices(
                devices, (uint)devices.Length, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
            if (!ok)
                return false;
            return true;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_INPUT)
            {
                try
                {
                    ProcessRawInput(m.LParam);
                }
                catch
                {
                }
            }
            base.WndProc(ref m);
        }

        private void ProcessRawInput(IntPtr rawInput)
        {
            uint size = 0;
            uint headerSize = (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER));
            uint first = GetRawInputData(rawInput, RID_INPUT, IntPtr.Zero, ref size, headerSize);
            if (first != 0 || size < headerSize + (uint)Marshal.SizeOf(typeof(RAWKEYBOARD)))
                return;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                uint second = GetRawInputData(rawInput, RID_INPUT, buffer, ref size, headerSize);
                if (second == uint.MaxValue || second == 0)
                    return;
                RAWINPUTHEADER header = (RAWINPUTHEADER)Marshal.PtrToStructure(
                    buffer, typeof(RAWINPUTHEADER));
                if (header.dwType != RIM_TYPEKEYBOARD)
                    return;

                RAWKEYBOARD keyboard = (RAWKEYBOARD)Marshal.PtrToStructure(
                    new IntPtr(buffer.ToInt64() + (long)headerSize), typeof(RAWKEYBOARD));
                if (keyboard.ExtraInformation == NativeInput.InjectedExtraInfo)
                    return;
                if (keyboard.VKey == 0 || keyboard.VKey >= 0xff)
                    return;

                bool down = (keyboard.Flags & RI_KEY_BREAK) == 0;
                bool extended = (keyboard.Flags & RI_KEY_E0) != 0;
                Action<int, int, bool, bool> handler = KeyChanged;
                if (handler != null)
                    handler((int)keyboard.VKey, (int)(keyboard.MakeCode & 0xff), extended, down);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
                DestroyHandle();
        }
    }

    internal sealed class LowLevelKeyboardHook : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;
        private const uint LLKHF_EXTENDED = 0x01;
        private const uint LLKHF_INJECTED = 0x10;

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(
            int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(
            IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        private readonly LowLevelKeyboardProc callback;
        private IntPtr hook;

        public event Action<int, int, bool, bool> KeyChanged;

        public LowLevelKeyboardHook()
        {
            callback = HookCallback;
        }

        public bool Install()
        {
            if (hook != IntPtr.Zero)
                return true;
            hook = SetWindowsHookEx(WH_KEYBOARD_LL, callback, GetModuleHandle(null), 0);
            return hook != IntPtr.Zero;
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                KBDLLHOOKSTRUCT info = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(
                    lParam, typeof(KBDLLHOOKSTRUCT));
                bool injected = (info.flags & LLKHF_INJECTED) != 0 ||
                                info.dwExtraInfo.ToUInt64() == NativeInput.InjectedExtraInfo;
                if (!injected)
                {
                    int message = wParam.ToInt32();
                    bool down = message == WM_KEYDOWN || message == WM_SYSKEYDOWN;
                    bool up = message == WM_KEYUP || message == WM_SYSKEYUP;
                    if (down || up)
                    {
                        bool extended = (info.flags & LLKHF_EXTENDED) != 0;
                        Action<int, int, bool, bool> handler = KeyChanged;
                        if (handler != null)
                            handler((int)info.vkCode, (int)(info.scanCode & 0xff), extended, down);
                    }
                }
            }
            return CallNextHookEx(hook, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            if (hook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(hook);
                hook = IntPtr.Zero;
            }
        }
    }
}
