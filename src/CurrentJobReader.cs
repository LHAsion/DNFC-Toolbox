using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace Dnfclf
{
    public sealed class CurrentCharacterSnapshot
    {
        public bool Valid { get; set; }
        public int ProcessId { get; set; }
        public int JobId { get; set; }
        public int GrowType { get; set; }
        public int SecondGrowType { get; set; }
        public string Name { get; set; }

        public CurrentCharacterSnapshot()
        {
            JobId = -1;
            GrowType = -1;
            SecondGrowType = -1;
            Name = string.Empty;
        }
    }

    // 严格遵守只读规则：仅使用 PROCESS_VM_READ | PROCESS_QUERY_INFORMATION、
    // VirtualQueryEx 与 ReadProcessMemory，绝不写入游戏内存或枚举怪物列表。
    public sealed class CurrentJobReader
    {
        private const uint PROCESS_VM_READ = 0x0010;
        private const uint PROCESS_QUERY_INFORMATION = 0x0400;
        private const uint MEM_COMMIT = 0x1000;
        private const uint PAGE_GUARD = 0x100;
        private const uint PAGE_READ_MASK = 0xEE;
        private const int ScanRetryIntervalMs = 15000;
        private const int ProcessMissingRetryIntervalMs = 3000;

        private const int OffsetClassImage = 0x00;
        private const int OffsetClassName = 0x10;
        private const int OffsetClassSelf = 0x78;
        private const int OffsetClassStaticFields = 0xB8;

        private const int OffsetMyUserInfoCharInfo = 0x28;
        private const int OffsetCharInfoJob = 0x20;
        private const int OffsetCharInfoGrowType = 0x24;
        private const int OffsetCharInfoSecondGrowType = 0x28;
        private const int OffsetCharInfoName = 0x30;

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORY_BASIC_INFORMATION64
        {
            public ulong BaseAddress;
            public ulong AllocationBase;
            public uint AllocationProtect;
            public uint alignment1;
            public ulong RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
            public uint alignment2;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern int VirtualQueryEx(
            IntPtr hProcess, ulong lpAddress, out MEMORY_BASIC_INFORMATION64 lpBuffer, int dwLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadProcessMemory(
            IntPtr process, ulong address, byte[] buffer, int size, out IntPtr bytesRead);

        private readonly object gate = new object();
        private readonly string cacheFile;
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();

        private int cachedPid;
        private long cachedStartTicks;
        private ulong cachedUserInfoManagerClass;
        private int lastScanAttemptTick;
        private int lastProcessProbeTick;
        private byte[] scanBuffer;

        public CurrentJobReader()
        {
            cacheFile = Path.Combine(DataPaths.ResolveDataDirectory(), "backend-types.json");
        }

        public CurrentCharacterSnapshot ReadCurrent()
        {
            CurrentCharacterSnapshot empty = new CurrentCharacterSnapshot();
            int pid;
            long startTicks;
            IntPtr hProc = OpenGameProcessCached(out pid, out startTicks);
            if (hProc == IntPtr.Zero)
                return empty;

            try
            {
                ulong uimClass;
                lock (gate)
                {
                    if (cachedPid != pid || cachedStartTicks != startTicks)
                    {
                        cachedPid = pid;
                        cachedStartTicks = startTicks;
                        cachedUserInfoManagerClass = 0;
                        lastScanAttemptTick = 0;
                    }
                    uimClass = cachedUserInfoManagerClass;
                }

                if (uimClass == 0 || !LooksLikeUserInfoManagerClass(hProc, uimClass))
                {
                    int now = Environment.TickCount;
                    bool shouldScan;
                    lock (gate)
                    {
                        shouldScan = lastScanAttemptTick == 0 ||
                            unchecked(now - lastScanAttemptTick) >= ScanRetryIntervalMs;
                        if (shouldScan)
                            lastScanAttemptTick = now;
                    }
                    if (!shouldScan)
                        return empty;

                    // 优先等待 DnfCacheWarmer 生成并命中 backend-types.json，
                    // 避免游戏启动初期并行执行两次全内存扫描导致加载卡顿。
                    ulong knownImage = TryReadImageFromBackendCache(hProc, pid, startTicks);
                    if (knownImage == 0)
                        return empty;

                    uimClass = FindUserInfoManagerClass(hProc, knownImage);
                    lock (gate)
                    {
                        cachedUserInfoManagerClass = uimClass;
                        if (uimClass != 0)
                            scanBuffer = null;
                    }
                    if (uimClass == 0)
                        return empty;
                }

                ulong staticFields = ReadU64(hProc, uimClass + OffsetClassStaticFields);
                if (staticFields == 0)
                    return empty;
                ulong myUserInfo = ReadU64(hProc, staticFields);
                if (myUserInfo == 0)
                    return empty;
                ulong charInfo = ReadU64(hProc, myUserInfo + OffsetMyUserInfoCharInfo);
                if (charInfo == 0)
                    return empty;

                int job = ReadI32(hProc, charInfo + OffsetCharInfoJob);
                int grow = ReadI32(hProc, charInfo + OffsetCharInfoGrowType);
                int secondGrow = ReadI32(hProc, charInfo + OffsetCharInfoSecondGrowType);
                string roleName = ReadIl2CppString(hProc, ReadU64(hProc, charInfo + OffsetCharInfoName));

                if (!JobCatalog.IsValid(job))
                    return empty;

                CurrentCharacterSnapshot snapshot = new CurrentCharacterSnapshot();
                snapshot.Valid = true;
                snapshot.ProcessId = pid;
                snapshot.JobId = job;
                snapshot.GrowType = grow;
                snapshot.SecondGrowType = secondGrow;
                snapshot.Name = roleName ?? string.Empty;
                return snapshot;
            }
            finally
            {
                CloseHandle(hProc);
            }
        }

        private IntPtr OpenGameProcessCached(out int pid, out long startTicks)
        {
            int knownPid;
            long knownStart;
            int now = Environment.TickCount;
            lock (gate)
            {
                knownPid = cachedPid;
                knownStart = cachedStartTicks;
            }

            if (knownPid > 0)
            {
                IntPtr quickHandle = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, knownPid);
                if (quickHandle != IntPtr.Zero)
                {
                    // 验证该 PID 确实已退出或仍是有效句柄；若读取不到进程基本信息再刷新。
                    pid = knownPid;
                    startTicks = knownStart;
                    return quickHandle;
                }
                ResetCache();
            }

            lock (gate)
            {
                if (lastProcessProbeTick != 0 &&
                    unchecked(now - lastProcessProbeTick) < ProcessMissingRetryIntervalMs)
                {
                    pid = 0;
                    startTicks = 0;
                    return IntPtr.Zero;
                }
                lastProcessProbeTick = now;
            }

            Process game = FindGameProcess();
            if (game == null)
            {
                ResetCache();
                pid = 0;
                startTicks = 0;
                return IntPtr.Zero;
            }

            using (game)
            {
                pid = game.Id;
                startTicks = 0;
                try
                {
                    startTicks = game.StartTime.ToUniversalTime().Ticks;
                }
                catch
                {
                }
                IntPtr hProc = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, pid);
                if (hProc == IntPtr.Zero)
                    return IntPtr.Zero;

                lock (gate)
                {
                    if (cachedPid != pid || cachedStartTicks != startTicks)
                    {
                        cachedPid = pid;
                        cachedStartTicks = startTicks;
                        cachedUserInfoManagerClass = 0;
                        lastScanAttemptTick = 0;
                    }
                }
                return hProc;
            }
        }

        private void ResetCache()
        {
            lock (gate)
            {
                cachedPid = 0;
                cachedStartTicks = 0;
                cachedUserInfoManagerClass = 0;
                lastScanAttemptTick = 0;
                scanBuffer = null;
            }
        }

        private static Process FindGameProcess()
        {
            try
            {
                Process[] list = Process.GetProcessesByName("DNFC");
                if (list == null || list.Length == 0)
                    return null;
                Process chosen = list[0];
                for (int i = 1; i < list.Length; i++)
                    list[i].Dispose();
                return chosen;
            }
            catch
            {
                return null;
            }
        }

        private ulong FindUserInfoManagerClass(IntPtr hProc, ulong knownImage)
        {
            int mbiSize = Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION64));
            ulong addr = 0x10000UL;
            ulong maxAddr = 0x100000000UL;
            byte[] chunk;
            lock (gate)
            {
                if (scanBuffer == null)
                    scanBuffer = new byte[4 * 1024 * 1024];
                chunk = scanBuffer;
            }
            byte[] imageBytes = BitConverter.GetBytes(knownImage);

            while (addr < maxAddr)
            {
                MEMORY_BASIC_INFORMATION64 mbi;
                if (VirtualQueryEx(hProc, addr, out mbi, mbiSize) == 0)
                    break;
                ulong next = mbi.BaseAddress + mbi.RegionSize;
                if (next <= addr)
                    break;
                if (mbi.State == MEM_COMMIT &&
                    (mbi.Protect & PAGE_GUARD) == 0 &&
                    (mbi.Protect & PAGE_READ_MASK) != 0)
                {
                    ulong pos = mbi.BaseAddress;
                    while (pos < next)
                    {
                        int toRead = (int)Math.Min((ulong)chunk.Length, next - pos);
                        IntPtr bytesRead;
                        if (ReadProcessMemory(hProc, pos, chunk, toRead, out bytesRead))
                        {
                            int n = bytesRead.ToInt32();
                            for (int i = 0; i <= n - 0xC0; i += 8)
                            {
                                if (chunk[i] != imageBytes[0] || chunk[i + 1] != imageBytes[1] ||
                                    chunk[i + 2] != imageBytes[2] || chunk[i + 3] != imageBytes[3] ||
                                    chunk[i + 4] != imageBytes[4] || chunk[i + 5] != imageBytes[5] ||
                                    chunk[i + 6] != imageBytes[6] || chunk[i + 7] != imageBytes[7])
                                    continue;
                                ulong klass = pos + (ulong)i;
                                ulong selfPtr = BitConverter.ToUInt64(chunk, i + OffsetClassSelf);
                                if (selfPtr != klass)
                                    continue;
                                ulong namePtr = BitConverter.ToUInt64(chunk, i + OffsetClassName);
                                if (namePtr < 0x10000UL || namePtr > 0x7FFFFFFFFFFFUL)
                                    continue;
                                string name = ReadCString(hProc, namePtr, 32);
                                if (!string.Equals(name, "UserInfoManager", StringComparison.Ordinal))
                                    continue;
                                if (LooksLikeUserInfoManagerClass(hProc, klass))
                                    return klass;
                            }
                        }
                        pos += (ulong)toRead;
                    }
                }
                addr = next;
            }
            return 0;
        }

        private ulong TryReadImageFromBackendCache(IntPtr hProc, int pid, long startTicks)
        {
            try
            {
                if (!File.Exists(cacheFile))
                    return 0;
                string json = File.ReadAllText(cacheFile, Encoding.UTF8);
                BackendCacheModel model = serializer.Deserialize<BackendCacheModel>(json);
                if (model == null || model.pid != pid)
                    return 0;
                if (startTicks != 0 && model.processStartTicks != 0 &&
                    Math.Abs(model.processStartTicks - startTicks) > 10000000L)
                    return 0;
                if (model.classes == null)
                    return 0;
                string hex;
                if (!model.classes.TryGetValue("BattleInfoManager", out hex) &&
                    !model.classes.TryGetValue("DNFObjectManager", out hex))
                    return 0;
                if (string.IsNullOrWhiteSpace(hex))
                    return 0;
                hex = hex.Trim();
                if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    hex = hex.Substring(2);
                ulong klass = Convert.ToUInt64(hex, 16);
                return ReadU64(hProc, klass + OffsetClassImage);
            }
            catch
            {
                return 0;
            }
        }

        private static bool LooksLikeUserInfoManagerClass(IntPtr hProc, ulong klass)
        {
            if (klass < 0x10000UL || klass > 0x7FFFFFFFFFFFUL)
                return false;
            if (ReadU64(hProc, klass + OffsetClassSelf) != klass)
                return false;
            string name = ReadCString(hProc, ReadU64(hProc, klass + OffsetClassName), 32);
            if (!string.Equals(name, "UserInfoManager", StringComparison.Ordinal))
                return false;
            ulong staticFields = ReadU64(hProc, klass + OffsetClassStaticFields);
            return staticFields >= 0x10000UL && staticFields <= 0x7FFFFFFFFFFFUL;
        }

        private static bool ReadBytes(IntPtr hProc, ulong addr, byte[] buf, int len)
        {
            if (addr < 0x10000UL || addr > 0x7FFFFFFFFFFFUL)
                return false;
            IntPtr read;
            return ReadProcessMemory(hProc, addr, buf, len, out read) && read.ToInt64() == len;
        }

        private static ulong ReadU64(IntPtr hProc, ulong addr)
        {
            byte[] b = new byte[8];
            return ReadBytes(hProc, addr, b, 8) ? BitConverter.ToUInt64(b, 0) : 0;
        }

        private static int ReadI32(IntPtr hProc, ulong addr)
        {
            byte[] b = new byte[4];
            return ReadBytes(hProc, addr, b, 4) ? BitConverter.ToInt32(b, 0) : -1;
        }

        private static string ReadCString(IntPtr hProc, ulong addr, int maxLen)
        {
            if (addr < 0x10000UL || addr > 0x7FFFFFFFFFFFUL)
                return null;
            byte[] b = new byte[maxLen];
            IntPtr read;
            if (!ReadProcessMemory(hProc, addr, b, maxLen, out read) || read.ToInt64() <= 0)
                return null;
            int end = 0;
            while (end < b.Length && b[end] != 0)
            {
                if (b[end] < 0x20 || b[end] > 0x7E)
                    return null;
                end++;
            }
            if (end == 0 || end == maxLen)
                return null;
            return Encoding.ASCII.GetString(b, 0, end);
        }

        private static string ReadIl2CppString(IntPtr hProc, ulong addr)
        {
            if (addr < 0x10000UL || addr > 0x7FFFFFFFFFFFUL)
                return string.Empty;
            int len = ReadI32(hProc, addr + 0x10);
            if (len <= 0 || len > 64)
                return string.Empty;
            byte[] b = new byte[len * 2];
            if (!ReadBytes(hProc, addr + 0x14, b, b.Length))
                return string.Empty;
            return Encoding.Unicode.GetString(b);
        }

        private sealed class BackendCacheModel
        {
            public int pid { get; set; }
            public long processStartTicks { get; set; }
            public Dictionary<string, string> classes { get; set; }
        }
    }
}
