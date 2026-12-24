using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Dnfclf
{
    internal interface IRepeaterInputSink
    {
        bool SendUp(KeySpec key);
        bool SendDown(KeySpec key);
        bool SendPulse(KeySpec key);
    }

    internal sealed class NativeRepeaterInputSink : IRepeaterInputSink
    {
        public bool SendUp(KeySpec key)
        {
            return NativeInput.SendUp(key);
        }

        public bool SendDown(KeySpec key)
        {
            return NativeInput.SendDown(key);
        }

        public bool SendPulse(KeySpec key)
        {
            return NativeInput.SendPulse(key);
        }
    }

    public sealed class RepeaterStatus
    {
        public bool Enabled { get; set; }
        public bool InputReady { get; set; }
        public string InputSource { get; set; }
        public int BindingCount { get; set; }
        public int ActiveBindingCount { get; set; }
        public int CurrentJobId { get; set; }
        public long PulseCount { get; set; }
        public string LastError { get; set; }
    }

    public sealed class RepeaterEngine : IDisposable
    {
        internal const double RepeatHoldDelayMilliseconds = 200.0;

        private sealed class ActiveBinding
        {
            public KeySpec Key;
            public int IntervalMs;
            public HashSet<int> Jobs;
            public bool PhysicallyDown;
            public bool InjectedDown;
            public double PressedAtMs;
            public double LastActivityMs;
            public double NextDownMs;
            public double ReleaseAtMs;

            public bool MatchesJob(int jobId)
            {
                return Jobs == null || Jobs.Count == 0 ||
                    (jobId >= 0 && Jobs.Contains(jobId));
            }
        }

        private readonly object gate = new object();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly List<ActiveBinding> bindings = new List<ActiveBinding>();
        private readonly Func<RepeaterForegroundState> foregroundStateProvider;
        private readonly IRepeaterInputSink inputSink;
        private RawKeyboardWindow rawWindow;
        private LowLevelKeyboardHook lowLevelHook;
        private Thread worker;
        private volatile bool stopping;
        private bool usingRawInput;
        private bool inputReady;
        private bool enabled;
        private bool initialized;
        private int currentJobId = -1;
        private string inputSource = "未启动";
        private string lastError = string.Empty;
        private long pulseCount;

        public event Action<string> SafetyDisabled;
        public event Action<int, int, bool, bool> PhysicalKeyChanged;

        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint uPeriod);

        public RepeaterEngine()
            : this(
                RepeaterForegroundGuard.GetForegroundState,
                new NativeRepeaterInputSink())
        {
        }

        internal RepeaterEngine(
            Func<RepeaterForegroundState> foregroundStateProvider,
            IRepeaterInputSink inputSink)
        {
            if (foregroundStateProvider == null)
                throw new ArgumentNullException("foregroundStateProvider");
            if (inputSink == null)
                throw new ArgumentNullException("inputSink");
            this.foregroundStateProvider = foregroundStateProvider;
            this.inputSink = inputSink;
        }

        public void Initialize()
        {
            if (initialized)
                return;
            initialized = true;
            timeBeginPeriod(1);

            rawWindow = new RawKeyboardWindow();
            rawWindow.KeyChanged += OnPhysicalKey;
            usingRawInput = rawWindow.Register();

            if (!usingRawInput)
            {
                lowLevelHook = new LowLevelKeyboardHook();
                lowLevelHook.KeyChanged += OnPhysicalKey;
                if (lowLevelHook.Install())
                {
                    inputReady = true;
                    inputSource = "低级键盘钩子";
                }
                else
                {
                    inputReady = false;
                    inputSource = "安装失败";
                    lastError = "Raw Input 和低级键盘钩子均无法安装";
                }
            }
            else
            {
                inputReady = true;
                inputSource = "Raw Input";
            }

            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            stopping = false;
            worker = new Thread(WorkerLoop);
            worker.IsBackground = true;
            worker.Name = "DNFCLF Repeater";
            worker.Start();
        }

        public RepeaterStatus GetStatus()
        {
            lock (gate)
            {
                RepeaterStatus status = new RepeaterStatus();
                status.Enabled = enabled;
                status.InputReady = inputReady;
                status.InputSource = inputSource;
                status.BindingCount = bindings.Count;
                int activeCount = 0;
                for (int i = 0; i < bindings.Count; i++)
                {
                    if (bindings[i].MatchesJob(currentJobId))
                        activeCount++;
                }
                status.ActiveBindingCount = activeCount;
                status.CurrentJobId = currentJobId;
                status.PulseCount = Interlocked.Read(ref pulseCount);
                status.LastError = lastError;
                return status;
            }
        }

        public bool SetEnabled(bool nextEnabled)
        {
            lock (gate)
            {
                if (nextEnabled && !inputReady)
                {
                    enabled = false;
                    lastError = "键盘输入监听未就绪";
                    return false;
                }
                enabled = nextEnabled;
                lastError = string.Empty;
                if (!enabled)
                    ReleaseInjectedLocked(true);
            }
            wake.Set();
            return true;
        }

        public void SetCurrentJob(int jobId)
        {
            int normalized = JobCatalog.IsValid(jobId) ? jobId : -1;
            bool changed = false;
            lock (gate)
            {
                if (currentJobId == normalized)
                    return;
                currentJobId = normalized;
                changed = true;
                for (int i = 0; i < bindings.Count; i++)
                {
                    ActiveBinding binding = bindings[i];
                    if (binding.MatchesJob(currentJobId))
                        continue;
                    if (binding.InjectedDown)
                    {
                        inputSink.SendUp(binding.Key);
                        binding.InjectedDown = false;
                    }
                    binding.PhysicallyDown = false;
                    binding.NextDownMs = 0;
                    binding.ReleaseAtMs = 0;
                }
            }
            if (changed)
                wake.Set();
        }

        public void UpdateBindings(IEnumerable<BindingConfig> nextBindings)
        {
            List<ActiveBinding> rebuilt = new List<ActiveBinding>();
            if (nextBindings != null)
            {
                foreach (BindingConfig item in nextBindings)
                {
                    KeySpec spec;
                    if (item == null || rebuilt.Count >= AppSettings.MaxBindings ||
                        !KeyCatalog.TryGet(item.KeyCode, out spec))
                        continue;
                    ActiveBinding active = new ActiveBinding();
                    active.Key = spec;
                    active.IntervalMs = AppSettings.ClampInterval(item.IntervalMs);
                    List<int> normalizedJobs = JobCatalog.NormalizeJobs(item.Jobs);
                    if (normalizedJobs.Count > 0)
                        active.Jobs = new HashSet<int>(normalizedJobs);
                    rebuilt.Add(active);
                }
            }

            lock (gate)
            {
                ReleaseInjectedLocked(true);
                bindings.Clear();
                bindings.AddRange(rebuilt);
                lastError = string.Empty;
            }
            wake.Set();
        }

        public void ReleaseAll()
        {
            lock (gate)
            {
                ReleaseInjectedLocked(true);
            }
            wake.Set();
        }

        internal void OnPhysicalKey(int vk, int scan, bool extended, bool down)
        {
            if (!initialized || stopping || !inputReady)
                return;

            Action<int, int, bool, bool> observer = PhysicalKeyChanged;
            if (observer != null)
            {
                try
                {
                    observer(vk, scan, extended, down);
                }
                catch
                {
                }
            }

            bool changed = false;
            RepeaterForegroundState foregroundState = foregroundStateProvider();
            lock (gate)
            {
                if (!enabled)
                    return;
                double now = clock.Elapsed.TotalMilliseconds;
                for (int i = 0; i < bindings.Count; i++)
                {
                    ActiveBinding binding = bindings[i];
                    if (!binding.Key.MatchesPhysical(vk, scan, extended))
                        continue;
                    if (!binding.MatchesJob(currentJobId))
                    {
                        if (!down && binding.PhysicallyDown)
                        {
                            binding.PhysicallyDown = false;
                            changed = true;
                        }
                        continue;
                    }
                    binding.LastActivityMs = now;
                    if (down)
                    {
                        if (foregroundState == RepeaterForegroundState.Other)
                        {
                            binding.PhysicallyDown = false;
                            continue;
                        }
                        if (foregroundState == RepeaterForegroundState.Chat)
                            continue;
                        if (!binding.PhysicallyDown)
                        {
                            binding.PhysicallyDown = true;
                            binding.PressedAtMs = now;
                            binding.LastActivityMs = now;
                            // 普通点按直接由游戏接收一次；持续按住后才开始注入连发。
                            binding.NextDownMs = now + RepeatHoldDelayMilliseconds;
                        }
                    }
                    else if (binding.PhysicallyDown)
                    {
                        binding.PhysicallyDown = false;
                    }
                    changed = true;
                }
            }
            if (changed)
                wake.Set();
        }

        private void WorkerLoop()
        {
            RepeaterForegroundState previousForegroundState =
                RepeaterForegroundState.Other;
            while (!stopping)
            {
                int waitMs = 20;
                bool notifySafety = false;
                string safetyReason = null;
                RepeaterForegroundState foregroundState =
                    foregroundStateProvider();
                bool resumedFromChat =
                    foregroundState == RepeaterForegroundState.Gameplay &&
                    previousForegroundState == RepeaterForegroundState.Chat;

                lock (gate)
                {
                    if (enabled && inputReady && bindings.Count > 0)
                    {
                        if (foregroundState == RepeaterForegroundState.Chat)
                        {
                            // 聊天时停止注入但保留已按下的物理键，关闭聊天后可自动恢复。
                            ReleaseInjectedLocked(false);
                        }
                        else if (foregroundState == RepeaterForegroundState.Other)
                        {
                            // 切出游戏或浏览器输入时清空状态，返回游戏后必须重新按下。
                            ReleaseInjectedLocked(true);
                        }
                        else
                        {
                        double now = clock.Elapsed.TotalMilliseconds;
                        if (resumedFromChat)
                        {
                            for (int i = 0; i < bindings.Count; i++)
                            {
                                ActiveBinding binding = bindings[i];
                                if (!binding.PhysicallyDown)
                                    continue;
                                binding.PressedAtMs = now;
                                binding.NextDownMs =
                                    now + RepeatHoldDelayMilliseconds;
                                binding.ReleaseAtMs = 0;
                            }
                        }
                        double nearestDue = now + 20.0;
                        bool hasActive = false;

                        for (int i = 0; i < bindings.Count; i++)
                        {
                            ActiveBinding binding = bindings[i];
                            if (!binding.MatchesJob(currentJobId))
                            {
                                if (binding.InjectedDown)
                                {
                                    inputSink.SendUp(binding.Key);
                                    binding.InjectedDown = false;
                                }
                                binding.PhysicallyDown = false;
                                continue;
                            }
                            if (!binding.PhysicallyDown)
                            {
                                if (binding.InjectedDown)
                                {
                                    inputSink.SendUp(binding.Key);
                                    binding.InjectedDown = false;
                                }
                                continue;
                            }

                            hasActive = true;
                            if (!usingRawInput && now - binding.PressedAtMs > 3000.0)
                            {
                                ReleaseInjectedLocked(true);
                                enabled = false;
                                lastError = "低级钩子超过 3 秒未收到物理键抬起，已安全停止";
                                notifySafety = true;
                                safetyReason = lastError;
                                hasActive = false;
                                break;
                            }

                            if (binding.InjectedDown && now >= binding.ReleaseAtMs)
                            {
                                if (!inputSink.SendUp(binding.Key))
                                    MarkFaultLocked(binding, "SendInput 抬起失败");
                                binding.InjectedDown = false;
                            }

                            if (binding.PhysicallyDown && now >= binding.NextDownMs)
                            {
                                RepeaterForegroundState sendState =
                                    foregroundStateProvider();
                                if (sendState != RepeaterForegroundState.Gameplay)
                                {
                                    ReleaseInjectedLocked(
                                        sendState == RepeaterForegroundState.Other);
                                    hasActive = false;
                                    break;
                                }
                                if (binding.IntervalMs <= 1)
                                {
                                    if (inputSink.SendPulse(binding.Key))
                                        Interlocked.Increment(ref pulseCount);
                                    else
                                        MarkFaultLocked(binding, "SendInput 连发失败");
                                    AdvanceSchedule(binding, now);
                                }
                                else if (!binding.InjectedDown)
                                {
                                    if (inputSink.SendDown(binding.Key))
                                    {
                                        binding.InjectedDown = true;
                                        double holdMs = Math.Min(
                                            3.0, Math.Max(1.0, binding.IntervalMs / 2.0));
                                        binding.ReleaseAtMs = now + holdMs;
                                        Interlocked.Increment(ref pulseCount);
                                    }
                                    else
                                    {
                                        MarkFaultLocked(binding, "SendInput 按下失败");
                                    }
                                    AdvanceSchedule(binding, now);
                                }
                            }

                            if (binding.PhysicallyDown)
                            {
                                double due = binding.NextDownMs;
                                if (binding.InjectedDown)
                                    due = Math.Min(due, binding.ReleaseAtMs);
                                if (due < nearestDue)
                                    nearestDue = due;
                            }
                        }

                        if (hasActive)
                        {
                            double delta = nearestDue - clock.Elapsed.TotalMilliseconds;
                            if (delta <= 0.5)
                                waitMs = 1;
                            else if (delta < 20.0)
                                waitMs = Math.Max(1, (int)Math.Ceiling(delta));
                        }
                        }
                    }
                }
                previousForegroundState = foregroundState;

                if (notifySafety)
                {
                    Action<string> handler = SafetyDisabled;
                    if (handler != null)
                        handler(safetyReason);
                }

                if (stopping)
                    break;
                wake.WaitOne(waitMs);
            }
        }

        private void MarkFaultLocked(ActiveBinding binding, string message)
        {
            binding.PhysicallyDown = false;
            if (binding.InjectedDown)
            {
                inputSink.SendUp(binding.Key);
                binding.InjectedDown = false;
            }
            lastError = message;
        }

        private static void AdvanceSchedule(ActiveBinding binding, double now)
        {
            binding.NextDownMs += binding.IntervalMs;
            if (now - binding.NextDownMs > binding.IntervalMs)
                binding.NextDownMs = now + binding.IntervalMs;
        }

        private void ReleaseInjectedLocked(bool clearPhysical)
        {
            for (int i = 0; i < bindings.Count; i++)
            {
                ActiveBinding binding = bindings[i];
                if (binding.InjectedDown)
                {
                    inputSink.SendUp(binding.Key);
                    binding.InjectedDown = false;
                }
                if (clearPhysical)
                {
                    binding.PhysicallyDown = false;
                    binding.NextDownMs = 0;
                    binding.ReleaseAtMs = 0;
                }
            }
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock ||
                e.Reason == SessionSwitchReason.SessionLogoff ||
                e.Reason == SessionSwitchReason.ConsoleDisconnect ||
                e.Reason == SessionSwitchReason.RemoteDisconnect)
            {
                SafetyStop("会话切换，连发已自动关闭");
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend)
                SafetyStop("系统休眠，连发已自动关闭");
        }

        private void SafetyStop(string reason)
        {
            lock (gate)
            {
                enabled = false;
                lastError = reason;
                ReleaseInjectedLocked(true);
            }
            wake.Set();
            Action<string> handler = SafetyDisabled;
            if (handler != null)
                handler(reason);
        }

        public void Dispose()
        {
            if (!initialized)
                return;
            stopping = true;
            wake.Set();
            try
            {
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            }
            catch
            {
            }
            lock (gate)
            {
                enabled = false;
                ReleaseInjectedLocked(true);
            }
            if (worker != null && worker.IsAlive)
                worker.Join(800);
            if (lowLevelHook != null)
                lowLevelHook.Dispose();
            if (rawWindow != null)
                rawWindow.Dispose();
            wake.Close();
            timeEndPeriod(1);
            initialized = false;
        }
    }
}
