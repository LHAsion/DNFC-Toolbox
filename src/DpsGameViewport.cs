using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Dnfclf
{
    internal static class DpsGameViewport
    {
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);

        public static bool TryResolve(int processId, out Rectangle viewport)
        {
            viewport = Rectangle.Empty;
            if (processId <= 0)
                return false;

            IntPtr bestHandle = IntPtr.Zero;
            long bestArea = 0;
            try
            {
                EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                {
                    uint ownerPid;
                    GetWindowThreadProcessId(hWnd, out ownerPid);
                    if (ownerPid != (uint)processId ||
                        !IsWindowVisible(hWnd) ||
                        IsIconic(hWnd))
                    {
                        return true;
                    }

                    RECT rect;
                    if (!GetClientRect(hWnd, out rect))
                        return true;
                    long width = Math.Max(0, rect.Right - rect.Left);
                    long height = Math.Max(0, rect.Bottom - rect.Top);
                    long area = width * height;
                    if (area > bestArea)
                    {
                        bestArea = area;
                        bestHandle = hWnd;
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch
            {
                bestHandle = IntPtr.Zero;
            }

            if (bestHandle == IntPtr.Zero)
            {
                try
                {
                    using (Process process = Process.GetProcessById(processId))
                        bestHandle = process.MainWindowHandle;
                }
                catch
                {
                    bestHandle = IntPtr.Zero;
                }
            }

            return TryReadClientViewport(bestHandle, out viewport);
        }

        private static bool TryReadClientViewport(IntPtr hWnd, out Rectangle viewport)
        {
            viewport = Rectangle.Empty;
            if (hWnd == IntPtr.Zero)
                return false;

            RECT rect;
            if (!GetClientRect(hWnd, out rect))
                return false;
            int width = rect.Right - rect.Left;
            int height = rect.Bottom - rect.Top;
            if (width < 320 || height < 240)
                return false;

            POINT origin = new POINT();
            if (!ClientToScreen(hWnd, ref origin))
                return false;
            viewport = new Rectangle(origin.X, origin.Y, width, height);
            return true;
        }
    }
}
