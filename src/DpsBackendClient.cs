using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Dnfclf
{
    public sealed class DpsBackendClient : IDisposable
    {
        public const int Port = 5188;
        private const string BaseUrl = "http://127.0.0.1:5188";
        private const int CacheTimeoutMs = 120000;

        private readonly object processGate = new object();
        private readonly object outputGate = new object();
        private readonly string backendExe;
        private readonly string warmerExe;
        private readonly string cacheFile;
        private readonly JavaScriptSerializer serializer;
        private Process ownedProcess;
        private Process activeWarmer;
        private DateTime lastSpawnUtc = DateTime.MinValue;
        private string lastLaunchError = string.Empty;
        private volatile bool disposing;
        private volatile bool stopRequested;
        private int lastWaitingForGame;

        public event Action<string> CacheProgress;

        public string BackendPath
        {
            get { return backendExe; }
        }

        public string CachePath
        {
            get { return cacheFile; }
        }

        public bool LastWaitingForGame
        {
            get { return Thread.VolatileRead(ref lastWaitingForGame) != 0; }
        }

        public DpsBackendClient()
        {
            backendExe = FindBackend();
            warmerExe = FindWarmer();
            string dataDir = DataPaths.ResolveDataDirectory();
            cacheFile = Path.Combine(dataDir, "backend-types.json");
            serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = int.MaxValue;
        }

        private static string FindBackend()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string first = Path.Combine(baseDir, "backend", "DnfcLiveDamage.exe");
            if (File.Exists(first))
                return first;
            return Path.Combine(baseDir, "DnfcLiveDamage.exe");
        }

        private static string FindWarmer()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string first = Path.Combine(baseDir, "warmer", "DnfCacheWarmer.exe");
            if (File.Exists(first))
                return first;
            string legacyRoot = Path.Combine(baseDir, "DnfCacheWarmer.exe");
            if (File.Exists(legacyRoot))
                return legacyRoot;
            return Path.Combine(baseDir, "backend", "DnfCacheWarmer.exe");
        }

        public void Enable()
        {
            lock (processGate)
            {
                stopRequested = false;
                lastSpawnUtc = DateTime.MinValue;
                lastLaunchError = string.Empty;
                SetWaitingForGame(false);
            }
        }

        public bool EnsureStarted(out string error)
        {
            error = string.Empty;
            SetWaitingForGame(false);
            lock (processGate)
            {
                if (disposing)
                {
                    error = "程序正在退出";
                    return false;
                }
                if (stopRequested)
                {
                    error = "DPS 功能已关闭";
                    return false;
                }

                DpsState probe;
                string requestError;
                bool backendReachable = TryGetState(350, out probe, out requestError);
                if (backendReachable && probe != null && probe.ok)
                {
                    lastLaunchError = string.Empty;
                    return true;
                }

                double retryDelayMs = LastWaitingForGame ? 5000 : 2500;
                if ((DateTime.UtcNow - lastSpawnUtc).TotalMilliseconds < retryDelayMs)
                {
                    error = lastLaunchError;
                    return backendReachable;
                }
                lastSpawnUtc = DateTime.UtcNow;

                bool ownedAlive = false;
                if (ownedProcess != null)
                {
                    try
                    {
                        ownedAlive = !ownedProcess.HasExited;
                    }
                    catch
                    {
                    }
                    if (!ownedAlive)
                    {
                        ownedProcess.Dispose();
                        ownedProcess = null;
                    }
                }

                if (!File.Exists(backendExe))
                {
                    lastLaunchError = "未找到只读内存后端：" + backendExe;
                    error = lastLaunchError;
                    return false;
                }
                if (!File.Exists(warmerExe))
                {
                    lastLaunchError = "未找到快速类型缓存助手：" + warmerExe;
                    error = lastLaunchError;
                    return false;
                }

                bool builtCache;
                bool noGame;
                bool waitingForRole;
                string warmError;
                if (!EnsureCacheLocked(
                    CacheTimeoutMs, out builtCache, out noGame, out waitingForRole, out warmError))
                {
                    if (noGame)
                    {
                        SetWaitingForGame(true);
                        lastLaunchError = "未检测到 DNFC，启动游戏后会自动连接";
                        error = lastLaunchError;
                        return backendReachable || ownedAlive;
                    }
                    if (waitingForRole)
                    {
                        SetWaitingForGame(true);
                        lastLaunchError = "等待进入角色，进入后自动连接 DPS";
                        error = lastLaunchError;
                        return backendReachable || ownedAlive;
                    }
                    else
                    {
                        lastLaunchError = string.IsNullOrEmpty(warmError)
                            ? "快速定位游戏类型失败" : warmError;
                    }
                    error = lastLaunchError;
                    return backendReachable || ownedAlive;
                }
                if (disposing || stopRequested)
                {
                    error = disposing ? "程序正在退出" : "DPS 功能已关闭";
                    return false;
                }

                // Any reachable backend reaching this point is still in a non-live
                // state. The validated cache now exists, so restart it once to
                // guarantee the backend loads that cache instead of continuing a
                // slow in-memory scan that began before the cache was ready.
                if (backendReachable || (ownedAlive && builtCache))
                {
                    try
                    {
                        Request("POST", "/api/shutdown", string.Empty, 500);
                    }
                    catch
                    {
                    }
                    WaitForHttpShutdown(1800);
                    if (ownedProcess != null)
                    {
                        try
                        {
                            if (!ownedProcess.WaitForExit(1200))
                                ownedProcess.Kill();
                        }
                        catch
                        {
                        }
                        ownedProcess.Dispose();
                        ownedProcess = null;
                    }
                    backendReachable = false;
                    ownedAlive = false;
                }
                if (backendReachable)
                {
                    lastLaunchError = string.Empty;
                    return true;
                }
                if (ownedAlive)
                {
                    // The backend we launched is still starting. The cache is already
                    // validated for this game process, so let its own retry finish.
                    error = lastLaunchError;
                    return true;
                }

                ReportCacheProgress("类型缓存已就绪，正在启动 DPS 读取后端…");
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(cacheFile));
                    ProcessStartInfo start = new ProcessStartInfo();
                    start.FileName = backendExe;
                    start.WorkingDirectory = Path.GetDirectoryName(backendExe);
                    start.UseShellExecute = false;
                    start.CreateNoWindow = true;
                    start.WindowStyle = ProcessWindowStyle.Hidden;
                    start.EnvironmentVariables["WUMING_BACKEND_CACHE"] = cacheFile;
                    ownedProcess = Process.Start(start);
                    if (ownedProcess == null)
                    {
                        lastLaunchError = "只读内存后端没有成功创建进程";
                        error = lastLaunchError;
                        return false;
                    }
                    lastLaunchError = string.Empty;
                    return true;
                }
                catch (Exception ex)
                {
                    lastLaunchError = "只读内存后端启动失败：" + ex.Message;
                    error = lastLaunchError;
                    return false;
                }
            }
        }

        public bool RestartWithWarmCache(out string error)
        {
            error = string.Empty;
            Process owned;
            lock (processGate)
            {
                owned = ownedProcess;
                ownedProcess = null;
                lastSpawnUtc = DateTime.MinValue;
            }
            if (owned != null)
            {
                try
                {
                    Request("POST", "/api/shutdown", string.Empty, 500);
                }
                catch
                {
                }
                try
                {
                    if (!owned.WaitForExit(1200))
                        owned.Kill();
                }
                catch
                {
                }
                owned.Dispose();
            }
            else
            {
                try
                {
                    Request("POST", "/api/shutdown", string.Empty, 500);
                }
                catch
                {
                }
            }
            WaitForHttpShutdown(1800);
            return EnsureStarted(out error);
        }

        public bool Stop(out string error)
        {
            error = string.Empty;
            stopRequested = true;
            KillActiveWarmer();
            lock (processGate)
            {
                Process owned = ownedProcess;
                ownedProcess = null;
                lastSpawnUtc = DateTime.MinValue;
                lastLaunchError = string.Empty;
                SetWaitingForGame(false);

                DpsState probe;
                string probeError;
                bool reachable = TryGetState(300, out probe, out probeError);
                string requestFailure = null;
                if (owned != null || reachable)
                {
                    try
                    {
                        Request("POST", "/api/shutdown", string.Empty, 700);
                    }
                    catch (Exception ex)
                    {
                        requestFailure = ex.Message;
                    }
                }
                if (owned != null)
                {
                    bool exited = false;
                    try
                    {
                        exited = owned.WaitForExit(1300);
                    }
                    catch
                    {
                    }
                    if (!exited)
                    {
                        try
                        {
                            if (!owned.HasExited)
                                owned.Kill();
                            owned.WaitForExit(800);
                        }
                        catch
                        {
                        }
                    }
                    owned.Dispose();
                }
                WaitForHttpShutdown(1800);
                DpsState after;
                string afterError;
                if (TryGetState(180, out after, out afterError))
                {
                    error = string.IsNullOrEmpty(requestFailure)
                        ? "DPS 后端未能在限定时间内关闭"
                        : "DPS 后端无法关闭：" + requestFailure;
                    return false;
                }
                return true;
            }
        }

        private bool EnsureCacheLocked(
            int timeoutMs, out bool builtCache, out bool noGame, out bool waitingForRole, out string error)
        {
            builtCache = false;
            noGame = false;
            waitingForRole = false;
            error = string.Empty;
            StringBuilder stderr = new StringBuilder();
            StringBuilder stdout = new StringBuilder();
            bool cacheBuilt = false;
            bool cacheHit = false;
            Process warmer = null;
            try
            {
                if (disposing || stopRequested)
                {
                    error = disposing ? "程序正在退出" : "DPS 功能已关闭";
                    return false;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(cacheFile));
                ProcessStartInfo start = new ProcessStartInfo();
                start.FileName = warmerExe;
                start.Arguments = "--backend " + QuoteArgument(backendExe) +
                                  " --cache " + QuoteArgument(cacheFile);
                start.WorkingDirectory = Path.GetDirectoryName(warmerExe);
                start.UseShellExecute = false;
                start.CreateNoWindow = true;
                start.WindowStyle = ProcessWindowStyle.Hidden;
                start.RedirectStandardOutput = true;
                start.RedirectStandardError = true;
                start.StandardOutputEncoding = Encoding.UTF8;
                start.StandardErrorEncoding = Encoding.UTF8;
                start.EnvironmentVariables["WUMING_BACKEND_CACHE"] = cacheFile;

                warmer = new Process();
                warmer.StartInfo = start;
                warmer.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data == null)
                        return;
                    lock (outputGate)
                        stdout.AppendLine(e.Data);
                    if (e.Data.StartsWith("STATUS|", StringComparison.Ordinal))
                        ReportCacheProgress(e.Data.Substring(7));
                    else if (e.Data.StartsWith("CACHE_BUILT|", StringComparison.Ordinal))
                        cacheBuilt = true;
                    else if (e.Data.StartsWith("CACHE_HIT|", StringComparison.Ordinal))
                        cacheHit = true;
                };
                warmer.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data == null)
                        return;
                    lock (outputGate)
                        stderr.AppendLine(e.Data);
                };
                if (!warmer.Start())
                {
                    error = "快速类型缓存助手没有成功启动";
                    return false;
                }
                Interlocked.Exchange(ref activeWarmer, warmer);
                if (disposing || stopRequested)
                {
                    try
                    {
                        if (!warmer.HasExited)
                            warmer.Kill();
                    }
                    catch
                    {
                    }
                    error = disposing ? "程序正在退出" : "DPS 功能已关闭";
                    return false;
                }
                warmer.BeginOutputReadLine();
                warmer.BeginErrorReadLine();
                if (!warmer.WaitForExit(timeoutMs))
                {
                    try
                    {
                        warmer.Kill();
                    }
                    catch
                    {
                    }
                    error = "快速类型扫描超过 " + (timeoutMs / 1000) + " 秒，已取消";
                    return false;
                }
                warmer.WaitForExit();
                if (disposing || stopRequested)
                {
                    error = disposing ? "程序正在退出" : "DPS 功能已关闭";
                    return false;
                }
                builtCache = cacheBuilt;
                if (warmer.ExitCode == 0 && (cacheBuilt || cacheHit))
                    return true;
                if (warmer.ExitCode == 2)
                {
                    noGame = true;
                    error = "未检测到 DNFC 进程";
                    return false;
                }
                lock (outputGate)
                {
                    string details = stderr.ToString().Trim();
                    if (string.IsNullOrEmpty(details))
                        details = stdout.ToString().Trim();
                    if (details.IndexOf("INSTANCES_MISSING|", StringComparison.Ordinal) >= 0 ||
                        details.IndexOf("CLASSES_MISSING|", StringComparison.Ordinal) >= 0)
                    {
                        waitingForRole = true;
                        error = "等待进入角色，进入后自动连接 DPS";
                        return false;
                    }
                    error = FlattenWarmerOutput(details);
                }
                if (string.IsNullOrEmpty(error))
                    error = "快速类型缓存助手退出码 " + warmer.ExitCode;
                return false;
            }
            catch (Exception ex)
            {
                error = "启动快速类型扫描失败：" + ex.Message;
                return false;
            }
            finally
            {
                if (warmer != null)
                {
                    Interlocked.CompareExchange(ref activeWarmer, null, warmer);
                    warmer.Dispose();
                }
            }
        }

        private static string FlattenWarmerOutput(string output)
        {
            if (string.IsNullOrEmpty(output))
                return string.Empty;
            string[] lines = output.Split(new char[] { '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int separator = line.IndexOf('|');
                if (separator >= 0 && separator + 1 < line.Length)
                    return line.Substring(separator + 1).Trim();
                if (!string.IsNullOrEmpty(line.Trim()))
                    return line.Trim();
            }
            return string.Empty;
        }

        private static string QuoteArgument(string value)
        {
            return "\"" + (value ?? string.Empty).Replace("\"", "\\\"") + "\"";
        }

        private void ReportCacheProgress(string text)
        {
            Action<string> handler = CacheProgress;
            if (handler != null && !disposing)
                handler(text);
        }

        private void SetWaitingForGame(bool waiting)
        {
            Interlocked.Exchange(ref lastWaitingForGame, waiting ? 1 : 0);
        }

        private void WaitForHttpShutdown(int timeoutMs)
        {
            Stopwatch watch = Stopwatch.StartNew();
            DpsState state;
            string error;
            while (watch.ElapsedMilliseconds < timeoutMs)
            {
                if (!TryGetState(180, out state, out error))
                    return;
                Thread.Sleep(100);
            }
        }

        public bool TryGetState(int timeoutMs, out DpsState state, out string error)
        {
            state = null;
            error = string.Empty;
            try
            {
                string json = Request("GET", "/api/state", null, timeoutMs);
                state = Parse(json);
                return true;
            }
            catch (Exception ex)
            {
                error = "DPS 后端未就绪：" + ex.Message;
                return false;
            }
        }

        public bool Reset(out string error)
        {
            error = string.Empty;
            try
            {
                Request("POST", "/api/reset", string.Empty, 1200);
                return true;
            }
            catch (Exception ex)
            {
                error = "重置 DPS 失败：" + ex.Message;
                return false;
            }
        }

        public static DpsState ParseForDiagnostics(string json)
        {
            JavaScriptSerializer parser = new JavaScriptSerializer();
            parser.MaxJsonLength = int.MaxValue;
            DpsState state = parser.Deserialize<DpsState>(json);
            NormalizeState(state);
            return state;
        }

        private static DpsState Parse(string json)
        {
            DpsState state = ParseForDiagnostics(json);
            if (state == null)
                throw new InvalidOperationException("后端返回了空状态");
            return state;
        }

        private static void NormalizeState(DpsState state)
        {
            if (state == null)
                throw new InvalidOperationException("后端返回格式不正确");
            if (state.players == null)
                state.players = new List<DpsPlayer>();
            if (state.status == null)
                state.status = string.Empty;
            if (state.message == null)
                state.message = string.Empty;
            if (state.timerState == null)
                state.timerState = string.Empty;
            // 房间怪物列表读取已被禁用，客户端同样不接收或使用这些字段。
            state.roomStateKnown = false;
            state.hasMonsters = false;
            state.monsterCount = 0;
            for (int i = 0; i < state.players.Count; i++)
            {
                DpsPlayer player = state.players[i];
                if (player == null)
                {
                    player = new DpsPlayer();
                    state.players[i] = player;
                }
                if (player.name == null)
                    player.name = string.Empty;
            }
        }

        private string Request(string method, string path, string body, int timeoutMs)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(BaseUrl + path);
            request.Method = method;
            request.Proxy = null;
            request.KeepAlive = false;
            request.Timeout = timeoutMs;
            request.ReadWriteTimeout = timeoutMs;
            request.Accept = "application/json";
            if (body != null)
            {
                byte[] payload = Encoding.UTF8.GetBytes(body);
                request.ContentType = "application/json";
                request.ContentLength = payload.Length;
                using (Stream stream = request.GetRequestStream())
                    stream.Write(payload, 0, payload.Length);
            }
            else if (method == "POST")
            {
                request.ContentLength = 0;
            }

            using (WebResponse response = request.GetResponse())
            using (Stream responseStream = response.GetResponseStream())
            using (StreamReader reader = new StreamReader(responseStream, Encoding.UTF8))
                return reader.ReadToEnd();
        }

        private void StopOwnedProcess()
        {
            Process process;
            lock (processGate)
            {
                process = ownedProcess;
                ownedProcess = null;
            }
            if (process == null)
                return;
            try
            {
                Request("POST", "/api/shutdown", string.Empty, 500);
            }
            catch
            {
            }
            try
            {
                if (process.WaitForExit(900))
                    return;
            }
            catch
            {
            }
            try
            {
                if (!process.HasExited)
                    process.Kill();
            }
            catch
            {
            }
            process.Dispose();
        }

        private void KillActiveWarmer()
        {
            Process warmer = Interlocked.Exchange(ref activeWarmer, null);
            if (warmer == null)
                return;
            try
            {
                if (!warmer.HasExited)
                    warmer.Kill();
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            disposing = true;
            stopRequested = true;
            KillActiveWarmer();
            StopOwnedProcess();
        }
    }
}
