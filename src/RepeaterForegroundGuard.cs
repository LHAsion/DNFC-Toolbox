using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Dnfclf
{
    internal enum RepeaterForegroundState
    {
        Other,
        Gameplay,
        Chat
    }

    internal static class RepeaterForegroundGuard
    {
        private const string GameProcessName = "DNFC";

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(
            IntPtr hWnd, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd,
            uint msg,
            IntPtr wParam,
            IntPtr lParam,
            uint flags,
            uint timeout,
            out IntPtr result);

        [DllImport("imm32.dll")]
        private static extern IntPtr ImmGetContext(IntPtr hWnd);

        [DllImport("imm32.dll")]
        private static extern bool ImmGetOpenStatus(IntPtr himc);

        [DllImport("imm32.dll")]
        private static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr himc);

        [DllImport("imm32.dll")]
        private static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hWnd);

        private static readonly object cacheGate = new object();
        private static uint cachedProcessId;
        private static bool cachedIsGame;
        private static int cachedAtTick;
        private static IntPtr cachedImeWindow;
        private static bool cachedImeOpen;
        private static int cachedImeAtTick;

        public static bool IsGameplayForeground()
        {
            return GetForegroundState() == RepeaterForegroundState.Gameplay;
        }

        internal static RepeaterForegroundState GetForegroundState()
        {
            IntPtr foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero)
                return RepeaterForegroundState.Other;

            uint processId;
            if (GetWindowThreadProcessId(foreground, out processId) == 0 ||
                processId == 0)
            {
                return RepeaterForegroundState.Other;
            }
            if (!IsGameProcess(processId))
                return RepeaterForegroundState.Other;
            return IsTextInputActive(foreground)
                ? RepeaterForegroundState.Chat
                : RepeaterForegroundState.Gameplay;
        }

        internal static bool IsDnfProcessName(string processName)
        {
            if (string.IsNullOrWhiteSpace(processName))
                return false;
            string normalized = processName.Trim();
            if (normalized.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring(0, normalized.Length - 4);
            return string.Equals(
                normalized,
                GameProcessName,
                StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsGameProcess(uint processId)
        {
            int now = Environment.TickCount;
            lock (cacheGate)
            {
                if (processId == cachedProcessId &&
                    unchecked(now - cachedAtTick) >= 0 &&
                    unchecked(now - cachedAtTick) < 1000)
                {
                    return cachedIsGame;
                }
            }

            bool isGame = false;
            try
            {
                using (Process process = Process.GetProcessById((int)processId))
                    isGame = IsDnfProcessName(process.ProcessName);
            }
            catch
            {
                isGame = false;
            }

            lock (cacheGate)
            {
                cachedProcessId = processId;
                cachedIsGame = isGame;
                cachedAtTick = now;
            }
            return isGame;
        }

        private static bool IsTextInputActive(IntPtr foreground)
        {
            int now = Environment.TickCount;
            lock (cacheGate)
            {
                if (foreground == cachedImeWindow &&
                    unchecked(now - cachedImeAtTick) >= 0 &&
                    unchecked(now - cachedImeAtTick) < 100)
                {
                    return cachedImeOpen;
                }
            }

            bool imeOpen = ReadImeOpen(foreground);
            lock (cacheGate)
            {
                cachedImeWindow = foreground;
                cachedImeOpen = imeOpen;
                cachedImeAtTick = now;
            }
            return imeOpen;
        }

        private static bool ReadImeOpen(IntPtr hWnd)
        {
            IntPtr context = ImmGetContext(hWnd);
            if (context != IntPtr.Zero)
            {
                try
                {
                    return ImmGetOpenStatus(context);
                }
                finally
                {
                    ImmReleaseContext(hWnd, context);
                }
            }

            IntPtr defaultIme = ImmGetDefaultIMEWnd(hWnd);
            if (defaultIme == IntPtr.Zero)
                return false;

            IntPtr result;
            IntPtr sent = SendMessageTimeout(
                defaultIme,
                0x0283,
                new IntPtr(0x0005),
                IntPtr.Zero,
                0x0002,
                25,
                out result);
            return sent != IntPtr.Zero && result != IntPtr.Zero;
        }
    }
}
