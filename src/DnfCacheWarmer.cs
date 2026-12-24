using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dnfclf.CacheWarm
{
    internal static unsafe class Program
    {
        private const int ChunkSize = 4 * 1024 * 1024;
        private const int Overlap = 64;
        private const ulong FastRegionStart = 0x10000UL;
        private const ulong FastRegionEnd = 0x100000000UL;
        private const uint ProcessVmRead = 0x0010;
        private const uint ProcessQueryInformation = 0x0400;
        private const uint MemCommit = 0x1000;
        private const uint MemPrivate = 0x20000;
        private const uint PageGuard = 0x100;
        private const int MaxOccurrencesPerName = 20000;

        private static readonly string[] ClassNames =
        {
            "PVECollector",
            "PVEDataSet",
            "CollectorManager",
            "BattleInfoManager",
            "DNFObjectManager",
            "DungeonSlotManager",
            "ChatManager",
            "RankScoreSystem",
        };

        private const int RequiredClassCount = 7;
        private const int RequiredInstanceCount = 4;

        private static readonly string[] InstanceNames =
        {
            "BattleInfoManager",
            "DNFObjectManager",
            "DungeonSlotManager",
            "ChatManager",
            "RankScoreSystem",
        };

        private static readonly string[] InstanceClassNames =
        {
            "BattleInfoManager",
            "DNFObjectManager",
            "DungeonSlotManager",
            "ChatManager",
            "RankScoreSystem",
        };

        private static readonly int[] ObjectManagerListOffsets =
        {
            56, 64, 192, 216, 232, 240, 248, 256, 280, 288, 344,
        };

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

        private sealed class MemoryRegion
        {
            public ulong Start;
            public ulong End;
            public ulong Size;

            public bool Contains(ulong address)
            {
                return address >= Start && address < End;
            }
        }

        private sealed class ScanChunk
        {
            public ulong Position;
            public int LogicalSize;
        }

        private sealed class PointerHit
        {
            public ulong Location;
            public ulong Value;
            public List<int> Indexes;
        }

        private sealed class ReflectionBridge : IDisposable
        {
            private const BindingFlags InstanceMethods =
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            private const BindingFlags StaticMethods =
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            private const BindingFlags StaticFields =
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

            private readonly Type readerType;
            private readonly Type programType;
            private readonly MethodInfo looksLikeNamedClass;
            private readonly MethodInfo looksLikeInstance;
            private readonly MethodInfo readNativeSettlementState;
            private readonly MethodInfo saveTypeCache;
            private readonly object reader;

            public ReflectionBridge(string backendPath)
            {
                Assembly assembly = Assembly.LoadFrom(Path.GetFullPath(backendPath));
                readerType = assembly.GetType("DnfcLiveDamage.MemoryScan", true);
                programType = assembly.GetType("DnfcLiveDamage.Program", true);
                reader = Activator.CreateInstance(readerType, true);
                MethodInfo attach = readerType.GetMethod("Attach", InstanceMethods);
                if (attach == null || !(bool)attach.Invoke(reader, null))
                    throw new InvalidOperationException(GetReaderError() ?? "无法连接 DNFC 进程");
                looksLikeNamedClass = programType.GetMethod("LooksLikeNamedClass", StaticMethods);
                looksLikeInstance = programType.GetMethod("LooksLikeInstance", StaticMethods);
                saveTypeCache = programType.GetMethod("TrySaveTypeCache", StaticMethods);
                foreach (MethodInfo method in programType.GetMethods(StaticMethods))
                {
                    if (method.Name == "ReadNativeSettlementState")
                    {
                        readNativeSettlementState = method;
                        break;
                    }
                }
                if (looksLikeNamedClass == null || looksLikeInstance == null ||
                    readNativeSettlementState == null || saveTypeCache == null)
                    throw new InvalidOperationException("后端校验接口与当前 DnfcLiveDamage.exe 不兼容");
                SetField("_reader", reader);
            }

            public int Pid
            {
                get { return (int)readerType.GetProperty("Pid", InstanceMethods).GetValue(reader, null); }
            }

            public long ProcessStartUtcTicks
            {
                get
                {
                    return (long)readerType.GetProperty(
                        "ProcessStartUtcTicks", InstanceMethods).GetValue(reader, null);
                }
            }

            private string GetReaderError()
            {
                PropertyInfo property = readerType.GetProperty("LastErrorText", InstanceMethods);
                return property == null ? null : Convert.ToString(property.GetValue(reader, null));
            }

            public bool ValidateClass(ulong address, string name)
            {
                return (bool)looksLikeNamedClass.Invoke(
                    null, new object[] { reader, address, name });
            }

            public bool ValidateInstance(ulong address, ulong classAddress)
            {
                return (bool)looksLikeInstance.Invoke(
                    null, new object[] { reader, address, classAddress });
            }

            public bool ValidateRankSettlement(ulong classAddress, ulong instance)
            {
                object[] args =
                {
                    reader,
                    classAddress,
                    instance,
                    0f, 0, 0, null, 0, 0, false, false, 0f, 0,
                };
                return (bool)readNativeSettlementState.Invoke(null, args);
            }

            public void SetField(string name, object value)
            {
                FieldInfo field = programType.GetField(name, StaticFields);
                if (field == null)
                    throw new MissingFieldException(programType.FullName, name);
                field.SetValue(null, value);
            }

            public void SetClassField(int index, ulong value)
            {
                SetField(ClassFieldNames[index], value);
            }

            public void SetInstanceField(int index, ulong value)
            {
                SetField(InstanceFieldNames[index], value);
            }

            public void SaveCache()
            {
                saveTypeCache.Invoke(null, new object[] { reader });
            }

            public void Dispose()
            {
                try
                {
                    setFieldReaderNull();
                    MethodInfo dispose = readerType.GetMethod("Dispose", InstanceMethods);
                    if (dispose != null)
                        dispose.Invoke(reader, null);
                }
                catch
                {
                }
            }

            private void setFieldReaderNull()
            {
                SetField("_reader", null);
            }
        }

        private static readonly string[] ClassFieldNames =
        {
            "_pveClass",
            "_dataSetClass",
            "_collectorManagerClass",
            "_battleInfoManagerClass",
            "_objectManagerClass",
            "_dungeonSlotManagerClass",
            "_chatManagerClass",
            "_rankScoreClass",
        };

        private static readonly string[] InstanceFieldNames =
        {
            "_battleInfoManagerInstance",
            "_objectManagerInstance",
            "_dungeonSlotManagerInstance",
            "_chatManagerInstance",
            "_rankScoreInstance",
        };

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(
            uint desiredAccess, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadProcessMemory(
            IntPtr process, IntPtr baseAddress, byte* buffer, int size, out IntPtr bytesRead);

        [DllImport("msvcrt.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern byte* memchr(byte* source, int character, UIntPtr count);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern UIntPtr VirtualQueryEx(
            IntPtr process, IntPtr address, out MEMORY_BASIC_INFORMATION64 info, UIntPtr length);

        private static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding = new UTF8Encoding(false);
            }
            catch
            {
            }
            try
            {
                string backend = GetArgument(args, "--backend");
                string cache = GetArgument(args, "--cache");
                if (string.IsNullOrEmpty(backend) || string.IsNullOrEmpty(cache))
                {
                    Console.Error.WriteLine("ARGUMENTS|需要 --backend 与 --cache");
                    return 1;
                }
                backend = Path.GetFullPath(backend);
                cache = Path.GetFullPath(cache);
                Environment.SetEnvironmentVariable("WUMING_BACKEND_CACHE", cache);

                int pid;
                long startTicks;
                if (!FindGame(out pid, out startTicks))
                {
                    Console.WriteLine("NO_GAME|未检测到 DNFC 进程");
                    return 2;
                }
                if (CacheLooksUsable(cache, pid, startTicks))
                {
                    Console.WriteLine("CACHE_HIT|" + pid + "|" + startTicks);
                    return 0;
                }

                Console.WriteLine("STATUS|正在准备只读类型缓存…");
                Stopwatch total = Stopwatch.StartNew();
                IntPtr process = OpenProcess(
                    ProcessVmRead | ProcessQueryInformation, false, pid);
                if (process == IntPtr.Zero)
                {
                    int code = Marshal.GetLastWin32Error();
                    Console.Error.WriteLine("OPEN_FAILED|OpenProcess 失败，Win32 " + code);
                    return 3;
                }

                try
                {
                    List<MemoryRegion> regions = QueryReadablePrivateRegions(process);
                    if (regions.Count == 0)
                    {
                        Console.Error.WriteLine("NO_REGIONS|没有可扫描的私有可读内存区域");
                        return 4;
                    }

                    Console.WriteLine("STATUS|正在快速扫描类名和类型指针…");
                    Dictionary<string, List<ulong>> occurrences = ScanClassNames(
                        process, regions, FastRegionStart, FastRegionEnd, true);
                    if (HasMissingOccurrences(occurrences, RequiredClassCount))
                    {
                        Console.WriteLine("STATUS|低地址区未找到全部类型名，继续扫描剩余区域…");
                        ScanClassNamesInto(process, regions, occurrences,
                            FastRegionStart, FastRegionEnd, false);
                    }
                    Dictionary<ulong, List<int>> referenceTargets =
                        BuildOccurrenceTargets(occurrences);
                    ulong[] classAddresses = new ulong[ClassNames.Length];

                    using (ReflectionBridge bridge = new ReflectionBridge(backend))
                    {
                        if (bridge.Pid != pid ||
                            Math.Abs(bridge.ProcessStartUtcTicks - startTicks) > TimeSpan.TicksPerSecond)
                            throw new InvalidOperationException("扫描期间 DNFC 进程已发生变化，请重试");

                        ResolveClasses(bridge, process, regions, referenceTargets,
                            classAddresses, FastRegionStart, FastRegionEnd, true);
                        if (HasMissing(classAddresses, RequiredClassCount))
                        {
                            Console.WriteLine("STATUS|类名位于低地址区之外，继续扫描剩余区域…");
                            ResolveClasses(bridge, process, regions, referenceTargets,
                                classAddresses, FastRegionStart, FastRegionEnd, false);
                        }
                        if (HasMissing(classAddresses, RequiredClassCount))
                        {
                            Console.Error.WriteLine("CLASSES_MISSING|" +
                                string.Join(",", MissingNames(
                                    ClassNames, classAddresses, RequiredClassCount)));
                            return 5;
                        }

                        Console.WriteLine("STATUS|已定位 " + CountNonZero(classAddresses) +
                            "/" + ClassNames.Length + " 类型，正在定位对象实例…");
                        Dictionary<ulong, List<int>> classTargets =
                            BuildClassTargets(classAddresses);
                        ulong[] instances = new ulong[InstanceNames.Length];
                        ResolveInstances(bridge, process, regions, classTargets,
                            classAddresses, instances, FastRegionStart, FastRegionEnd, true);
                        if (HasMissing(instances, RequiredInstanceCount))
                        {
                            Console.WriteLine("STATUS|继续扫描剩余区域定位对象实例…");
                            ResolveInstances(bridge, process, regions, classTargets,
                                classAddresses, instances, FastRegionStart, FastRegionEnd, false);
                        }
                        if (HasMissing(instances, RequiredInstanceCount))
                        {
                            Console.Error.WriteLine("INSTANCES_MISSING|" +
                                string.Join(",", MissingNames(
                                    InstanceNames, instances, RequiredInstanceCount)));
                            return 6;
                        }

                        Console.WriteLine("STATUS|对象已校验，正在写入类型缓存…");
                        for (int i = 0; i < classAddresses.Length; i++)
                            bridge.SetClassField(i, classAddresses[i]);
                        for (int i = 0; i < instances.Length; i++)
                            bridge.SetInstanceField(i, instances[i]);
                        bridge.SaveCache();
                        if (!CacheLooksUsable(cache, pid, startTicks))
                        {
                            Console.Error.WriteLine("CACHE_WRITE_FAILED|缓存文件未生成或内容不完整：" + cache);
                            return 7;
                        }
                        if (bridge.Pid != pid ||
                            Math.Abs(bridge.ProcessStartUtcTicks - startTicks) > TimeSpan.TicksPerSecond)
                            throw new InvalidOperationException("扫描期间 DNFC 进程已发生变化");
                    }

                    Console.WriteLine("CACHE_BUILT|" + total.ElapsedMilliseconds + "|" + pid);
                    return 0;
                }
                finally
                {
                    CloseHandle(process);
                }
            }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException && ex.InnerException != null
                    ? ex.InnerException : ex;
                Console.Error.WriteLine("ERROR|" + inner.GetType().Name + ": " + inner.Message);
                return 9;
            }
        }

        private static string GetArgument(string[] args, string name)
        {
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == name)
                    return args[i + 1];
            }
            return string.Empty;
        }

        private static bool FindGame(out int pid, out long startTicks)
        {
            pid = 0;
            startTicks = 0;
            Process newest = null;
            foreach (Process process in Process.GetProcessesByName("DNFC"))
            {
                try
                {
                    if (newest == null || process.StartTime > newest.StartTime)
                    {
                        if (newest != null)
                            newest.Dispose();
                        newest = process;
                    }
                    else
                    {
                        process.Dispose();
                    }
                }
                catch
                {
                    process.Dispose();
                }
            }
            if (newest == null)
                return false;
            try
            {
                pid = newest.Id;
                startTicks = newest.StartTime.ToUniversalTime().Ticks;
                return true;
            }
            finally
            {
                newest.Dispose();
            }
        }

        private static bool CacheLooksUsable(string cachePath, int pid, long startTicks)
        {
            try
            {
                if (!File.Exists(cachePath))
                    return false;
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = int.MaxValue;
                Dictionary<string, object> root =
                    serializer.DeserializeObject(File.ReadAllText(cachePath, Encoding.UTF8))
                    as Dictionary<string, object>;
                if (root == null || Convert.ToInt32(root["schemaVersion"]) != 1 ||
                    Convert.ToInt32(root["pid"]) != pid ||
                    Convert.ToInt64(root["processStartTicks"]) != startTicks)
                    return false;
                Dictionary<string, object> classes = root["classes"] as Dictionary<string, object>;
                Dictionary<string, object> instances = root["instances"] as Dictionary<string, object>;
                if (classes == null || instances == null)
                    return false;
                for (int i = 0; i < RequiredClassCount; i++)
                {
                    string name = ClassNames[i];
                    if (!IsNonZeroHex(classes.ContainsKey(name) ? classes[name] : null))
                        return false;
                }
                for (int i = 0; i < RequiredInstanceCount; i++)
                {
                    string name = InstanceNames[i];
                    if (!IsNonZeroHex(instances.ContainsKey(name) ? instances[name] : null))
                        return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsNonZeroHex(object value)
        {
            string text = Convert.ToString(value, CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(text))
                return false;
            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                text = text.Substring(2);
            ulong number;
            return ulong.TryParse(text, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out number) && number != 0;
        }

        private static List<MemoryRegion> QueryReadablePrivateRegions(IntPtr process)
        {
            List<MemoryRegion> regions = new List<MemoryRegion>();
            ulong address = 0x10000;
            uint structSize = (uint)Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION64));
            while (address < 0x7fffffff0000UL)
            {
                MEMORY_BASIC_INFORMATION64 info;
                UIntPtr result = VirtualQueryEx(
                    process, new IntPtr(unchecked((long)address)), out info, new UIntPtr(structSize));
                if (result == UIntPtr.Zero || info.RegionSize == 0)
                    break;
                ulong regionStart = info.BaseAddress;
                ulong regionEnd;
                if (ulong.MaxValue - regionStart < info.RegionSize)
                    regionEnd = ulong.MaxValue;
                else
                    regionEnd = regionStart + info.RegionSize;

                bool readable = (info.Protect & PageGuard) == 0 &&
                    ((info.Protect & 0xff) & 0xee) != 0;
                if (info.State == MemCommit && info.Type == MemPrivate && readable &&
                    regionStart < 0x800000000000UL)
                {
                    if (regionEnd > 0x800000000000UL)
                        regionEnd = 0x800000000000UL;
                    if (regionEnd > regionStart)
                    {
                        MemoryRegion region = new MemoryRegion();
                        region.Start = regionStart;
                        region.End = regionEnd;
                        region.Size = regionEnd - regionStart;
                        regions.Add(region);
                    }
                }
                if (regionEnd <= address)
                    break;
                address = regionEnd;
            }
            return regions;
        }

        private static Dictionary<string, List<ulong>> ScanClassNames(
            IntPtr process,
            List<MemoryRegion> regions,
            ulong rangeStart,
            ulong rangeEnd,
            bool onlyRange)
        {
            Dictionary<string, List<ulong>> result = new Dictionary<string, List<ulong>>();
            ScanClassNamesInto(
                process, regions, result, rangeStart, rangeEnd, onlyRange);
            return result;
        }

        private static void ScanClassNamesInto(
            IntPtr process,
            List<MemoryRegion> regions,
            Dictionary<string, List<ulong>> result,
            ulong rangeStart,
            ulong rangeEnd,
            bool onlyRange)
        {
            List<byte[]>[] byFirst = new List<byte[]>[256];
            List<byte> uniqueFirstBytes = new List<byte>();
            for (int i = 0; i < ClassNames.Length; i++)
            {
                if (!result.ContainsKey(ClassNames[i]))
                    result[ClassNames[i]] = new List<ulong>();
                byte[] pattern = Encoding.ASCII.GetBytes(ClassNames[i] + "\0");
                byte first = pattern[0];
                if (byFirst[first] == null)
                {
                    byFirst[first] = new List<byte[]>();
                    uniqueFirstBytes.Add(first);
                }
                byFirst[first].Add(pattern);
            }

            byte[] buffer = new byte[ChunkSize + Overlap];
            foreach (MemoryRegion region in regions)
            {
                bool withinRange = region.Start >= rangeStart && region.End <= rangeEnd;
                bool intersects = region.End > rangeStart && region.Start < rangeEnd;
                if ((onlyRange && !intersects) || (!onlyRange && withinRange))
                    continue;
                ulong scanStart = onlyRange ? Math.Max(region.Start, rangeStart) : region.Start;
                ulong scanEnd = onlyRange ? Math.Min(region.End, rangeEnd) : region.End;
                ulong position = scanStart;
                while (position < scanEnd)
                {
                    ulong remaining = scanEnd - position;
                    int logicalSize = (int)Math.Min((ulong)ChunkSize, remaining);
                    ulong remainingToRegionEnd = region.End - position;
                    int readSize = (int)Math.Min(
                        (ulong)buffer.Length, remainingToRegionEnd);
                    IntPtr bytesRead;
                    fixed (byte* pointer = buffer)
                    {
                        if (!ReadProcessMemory(process, new IntPtr(unchecked((long)position)),
                            pointer, readSize, out bytesRead))
                        {
                            position += (ulong)logicalSize;
                            continue;
                        }
                    }
                    int actualRead = bytesRead.ToInt32();
                    int scanLimit = Math.Min(logicalSize, actualRead);
                    fixed (byte* pointer = buffer)
                    {
                        for (int firstIndex = 0; firstIndex < uniqueFirstBytes.Count; firstIndex++)
                        {
                            byte first = uniqueFirstBytes[firstIndex];
                            List<byte[]> candidates = byFirst[first];
                            int searchOffset = 0;
                            while (searchOffset < scanLimit)
                            {
                                int remainingRead = actualRead - searchOffset;
                                if (remainingRead <= 0)
                                    break;
                                byte* found = memchr(pointer + searchOffset, first,
                                    new UIntPtr((uint)remainingRead));
                                if (found == null)
                                    break;
                                int offset = (int)(found - pointer);
                                if (offset >= scanLimit)
                                    break;
                                searchOffset = offset + 1;
                                for (int c = 0; c < candidates.Count; c++)
                                {
                                    byte[] pattern = candidates[c];
                                    if (offset + pattern.Length > actualRead)
                                        continue;
                                    bool match = true;
                                    for (int j = 1; j < pattern.Length; j++)
                                    {
                                        if (pointer[offset + j] != pattern[j])
                                        {
                                            match = false;
                                            break;
                                        }
                                    }
                                    if (!match)
                                        continue;
                                    string name = Encoding.ASCII.GetString(
                                        pattern, 0, pattern.Length - 1);
                                    List<ulong> list = result[name];
                                    if (list.Count < MaxOccurrencesPerName)
                                        list.Add(position + (ulong)offset);
                                }
                            }
                        }
                    }
                    position += (ulong)logicalSize;
                }
            }
        }

        private static Dictionary<ulong, List<int>> BuildOccurrenceTargets(
            Dictionary<string, List<ulong>> occurrences)
        {
            Dictionary<ulong, List<int>> targets = new Dictionary<ulong, List<int>>();
            for (int i = 0; i < ClassNames.Length; i++)
            {
                List<ulong> addresses;
                if (!occurrences.TryGetValue(ClassNames[i], out addresses))
                    continue;
                foreach (ulong address in addresses)
                {
                    List<int> indexes;
                    if (!targets.TryGetValue(address, out indexes))
                    {
                        indexes = new List<int>();
                        targets[address] = indexes;
                    }
                    if (!indexes.Contains(i))
                        indexes.Add(i);
                }
            }
            return targets;
        }

        private static Dictionary<ulong, List<int>> BuildClassTargets(ulong[] classes)
        {
            Dictionary<ulong, List<int>> targets = new Dictionary<ulong, List<int>>();
            for (int i = 0; i < InstanceClassNames.Length; i++)
            {
                int classIndex = Array.IndexOf(ClassNames, InstanceClassNames[i]);
                ulong address = classes[classIndex];
                List<int> roles;
                if (!targets.TryGetValue(address, out roles))
                {
                    roles = new List<int>();
                    targets[address] = roles;
                }
                roles.Add(i);
            }
            return targets;
        }

        private static void ResolveClasses(
            ReflectionBridge bridge,
            IntPtr process,
            List<MemoryRegion> regions,
            Dictionary<ulong, List<int>> targets,
            ulong[] classes,
            ulong rangeStart,
            ulong rangeEnd,
            bool onlyRange)
        {
            ScanPointerHits(process, regions, targets, rangeStart, rangeEnd, onlyRange,
                delegate(ulong location, ulong value, List<int> indexes)
                {
                    if (location < 16)
                        return;
                    ulong candidate = location - 16;
                    foreach (int index in indexes)
                    {
                        if (classes[index] != 0)
                            continue;
                        if (bridge.ValidateClass(candidate, ClassNames[index]))
                        {
                            classes[index] = candidate;
                            Console.WriteLine("STATUS|已定位类型 " +
                                CountNonZero(classes) + "/" + classes.Length +
                                " · " + ClassNames[index]);
                        }
                    }
                });
        }

        private static void ResolveInstances(
            ReflectionBridge bridge,
            IntPtr process,
            List<MemoryRegion> regions,
            Dictionary<ulong, List<int>> targets,
            ulong[] classes,
            ulong[] instances,
            ulong rangeStart,
            ulong rangeEnd,
            bool onlyRange)
        {
            ScanPointerHits(process, regions, targets, rangeStart, rangeEnd, onlyRange,
                delegate(ulong location, ulong value, List<int> roles)
                {
                    foreach (int role in roles)
                    {
                        if (instances[role] != 0)
                            continue;
                        int classIndex = Array.IndexOf(ClassNames, InstanceClassNames[role]);
                        ulong classAddress = classes[classIndex];
                        bool valid = false;
                        if (role == 0)
                            valid = ValidateBattleInfoManager(process, classAddress, classes, location);
                        else if (role == 1)
                            valid = ValidateObjectManager(process, location, classAddress);
                        else if (role == 2)
                            valid = ValidateDungeonSlotManager(process, location, classAddress);
                        else if (role == 3)
                            valid = ValidateChatManager(process, location, classAddress);
                        else if (role == 4)
                            valid = bridge.ValidateRankSettlement(classAddress, location);
                        if (valid && bridge.ValidateInstance(location, classAddress))
                        {
                            instances[role] = location;
                            Console.WriteLine("STATUS|已定位对象 " +
                                CountNonZero(instances) + "/" + instances.Length +
                                " · " + InstanceNames[role]);
                        }
                    }
                });
        }

        private static void ScanPointerHits(
            IntPtr process,
            List<MemoryRegion> regions,
            Dictionary<ulong, List<int>> targets,
            ulong rangeStart,
            ulong rangeEnd,
            bool onlyRange,
            Action<ulong, ulong, List<int>> onHit)
        {
            if (targets.Count == 0)
                return;
            ulong minTarget = ulong.MaxValue;
            ulong maxTarget = 0;
            foreach (ulong target in targets.Keys)
            {
                if (target < minTarget)
                    minTarget = target;
                if (target > maxTarget)
                    maxTarget = target;
            }

            List<ScanChunk> chunks = new List<ScanChunk>();
            foreach (MemoryRegion region in regions)
            {
                bool withinRange = region.Start >= rangeStart && region.End <= rangeEnd;
                bool intersects = region.End > rangeStart && region.Start < rangeEnd;
                if ((onlyRange && !intersects) || (!onlyRange && withinRange))
                    continue;
                ulong start = onlyRange ? Math.Max(region.Start, rangeStart) : region.Start;
                ulong end = onlyRange ? Math.Min(region.End, rangeEnd) : region.End;
                start = (start + 7UL) & ~7UL;
                if (end <= start + 7UL)
                    continue;
                ulong position = start;
                while (position + 7UL < end)
                {
                    int logicalSize = (int)Math.Min(
                        (ulong)ChunkSize, end - position);
                    ScanChunk chunk = new ScanChunk();
                    chunk.Position = position;
                    chunk.LogicalSize = logicalSize;
                    chunks.Add(chunk);
                    position += (ulong)logicalSize;
                }
            }

            ConcurrentQueue<PointerHit> hits = new ConcurrentQueue<PointerHit>();
            ParallelOptions options = new ParallelOptions();
            options.MaxDegreeOfParallelism = Math.Max(
                1, Math.Min(4, Environment.ProcessorCount));
            Parallel.ForEach(
                chunks,
                options,
                delegate() { return new byte[ChunkSize]; },
                delegate(ScanChunk chunk, ParallelLoopState state, byte[] buffer)
                {
                    IntPtr bytesRead;
                    fixed (byte* pointer = buffer)
                    {
                        if (!ReadProcessMemory(
                            process,
                            new IntPtr(unchecked((long)chunk.Position)),
                            pointer,
                            chunk.LogicalSize,
                            out bytesRead))
                            return buffer;
                    }
                    int actualRead = bytesRead.ToInt32();
                    int scanBytes = Math.Min(chunk.LogicalSize, actualRead);
                    fixed (byte* pointer = buffer)
                    {
                        for (int offset = 0; offset + 8 <= scanBytes; offset += 8)
                        {
                            ulong value = *(ulong*)(pointer + offset);
                            if (value < minTarget || value > maxTarget)
                                continue;
                            List<int> indexes;
                            if (!targets.TryGetValue(value, out indexes))
                                continue;
                            PointerHit hit = new PointerHit();
                            hit.Location = chunk.Position + (ulong)offset;
                            hit.Value = value;
                            hit.Indexes = indexes;
                            hits.Enqueue(hit);
                        }
                    }
                    return buffer;
                },
                delegate(byte[] buffer) { });

            List<PointerHit> ordered = new List<PointerHit>(hits);
            ordered.Sort(delegate(PointerHit a, PointerHit b)
            {
                return a.Location.CompareTo(b.Location);
            });
            for (int i = 0; i < ordered.Count; i++)
            {
                PointerHit hit = ordered[i];
                onHit(hit.Location, hit.Value, hit.Indexes);
            }
        }

        private static bool ValidateBattleInfoManager(
            IntPtr process, ulong classAddress, ulong[] classes, ulong instance)
        {
            byte[] data = ReadBytes(process, instance, 56);
            if (data == null || ReadU64(data, 0) != classAddress)
                return false;
            ulong collector = ReadU64(data, 48);
            if (collector == 0)
                return false;
            byte[] first = ReadBytes(process, collector, 8);
            int collectorClassIndex = Array.IndexOf(ClassNames, "CollectorManager");
            return first != null && ReadU64(first, 0) == classes[collectorClassIndex];
        }

        private static bool ValidateObjectManager(
            IntPtr process, ulong instance, ulong classAddress)
        {
            byte[] data = ReadBytes(process, instance, 368);
            if (data == null || ReadU64(data, 0) != classAddress)
                return false;
            int validLists = 0;
            foreach (int offset in ObjectManagerListOffsets)
            {
                ulong list = ReadU64(data, offset);
                if (list == 0)
                    continue;
                byte[] header = ReadBytes(process, list, 32);
                if (header == null)
                    continue;
                int count = BitConverter.ToInt32(header, 24);
                if (count < 0 || count > 4096)
                    continue;
                if (count == 0)
                {
                    validLists++;
                    continue;
                }
                ulong items = ReadU64(header, 16);
                if (items == 0)
                    continue;
                byte[] itemsHeader = ReadBytes(process, items, 32);
                if (itemsHeader == null)
                    continue;
                int capacity = BitConverter.ToInt32(itemsHeader, 24);
                if (capacity >= count && capacity <= 65536)
                    validLists++;
            }
            return validLists >= 6;
        }

        private static bool ValidateDungeonSlotManager(
            IntPtr process, ulong instance, ulong classAddress)
        {
            byte[] data = ReadBytes(process, instance, 144);
            if (data == null || ReadU64(data, 0) != classAddress ||
                BitConverter.ToInt32(data, 16) != 1 ||
                BitConverter.ToInt32(data, 32) != 2)
                return false;
            int first = BitConverter.ToInt32(data, 80);
            int second = BitConverter.ToInt32(data, 92);
            int third = BitConverter.ToInt32(data, 136);
            return first >= 0 && first <= 8 &&
                   second >= -1 && second <= 200000 &&
                   third >= -1 && third <= 200000;
        }

        private static bool ValidateChatManager(
            IntPtr process, ulong instance, ulong classAddress)
        {
            byte[] data = ReadBytes(process, instance, 152);
            if (data == null || ReadU64(data, 0) != classAddress ||
                BitConverter.ToInt32(data, 16) != 1 ||
                BitConverter.ToInt32(data, 32) != 2)
                return false;
            ulong list = ReadU64(data, 144);
            if (list == 0)
                return false;
            byte[] header = ReadBytes(process, list, 32);
            if (header == null)
                return false;
            int count = BitConverter.ToInt32(header, 24);
            return count >= 0 && count <= 2000;
        }

        private static byte[] ReadBytes(IntPtr process, ulong address, int size)
        {
            byte[] buffer = new byte[size];
            IntPtr bytesRead;
            fixed (byte* pointer = buffer)
            {
                if (!ReadProcessMemory(process, new IntPtr(unchecked((long)address)),
                    pointer, size, out bytesRead))
                    return null;
            }
            return bytesRead.ToInt32() == size ? buffer : null;
        }

        private static ulong ReadU64(byte[] data, int offset)
        {
            return BitConverter.ToUInt64(data, offset);
        }

        private static bool HasMissing(ulong[] values, int requiredCount)
        {
            for (int i = 0; i < requiredCount; i++)
            {
                if (values[i] == 0)
                    return true;
            }
            return false;
        }

        private static bool HasMissingOccurrences(
            Dictionary<string, List<ulong>> occurrences, int requiredCount)
        {
            for (int i = 0; i < requiredCount; i++)
            {
                List<ulong> addresses;
                if (!occurrences.TryGetValue(ClassNames[i], out addresses) ||
                    addresses.Count == 0)
                    return true;
            }
            return false;
        }

        private static int CountNonZero(ulong[] values)
        {
            int count = 0;
            foreach (ulong value in values)
            {
                if (value != 0)
                    count++;
            }
            return count;
        }

        private static string MissingNames(string[] names, ulong[] values, int requiredCount)
        {
            List<string> missing = new List<string>();
            for (int i = 0; i < requiredCount; i++)
            {
                if (values[i] == 0)
                    missing.Add(names[i]);
            }
            return string.Join(",", missing);
        }
    }
}
