using System;
using System.Collections.Generic;

namespace Dnfclf
{
    public sealed class BindingConfig
    {
        public string KeyCode { get; set; }
        public int IntervalMs { get; set; }
        public List<int> Jobs { get; set; }

        public BindingConfig()
        {
            Jobs = new List<int>();
        }
    }

    public sealed class AppConfig
    {
        public bool Enabled { get; set; }
        public bool OverlayEnabled { get; set; }
        public string DpsHotkeyKeyCode { get; set; }
        public int DpsHotkeyModifiers { get; set; }
        public string RepeaterHotkeyKeyCode { get; set; }
        public int RepeaterHotkeyModifiers { get; set; }
        public List<BindingConfig> Bindings { get; set; }

        public AppConfig()
        {
            Enabled = true;
            DpsHotkeyKeyCode = "F12";
            DpsHotkeyModifiers = 0;
            RepeaterHotkeyKeyCode = "F11";
            RepeaterHotkeyModifiers = 0;
            Bindings = new List<BindingConfig>();
        }
    }

    public sealed class DpsPlayer
    {
        public int index { get; set; }
        public string name { get; set; }
        public bool isSelf { get; set; }
        public double totalDamage { get; set; }
        public double maxDamage { get; set; }
        public double maxCombo { get; set; }
        public double maxDamageCombo { get; set; }
        public double maxComboDamage { get; set; }
        public double highestDamage { get; set; }
        public double damageToBoss { get; set; }
        public double damageToNamed { get; set; }
        public double damageToNormal { get; set; }
        public double totalCombo { get; set; }
        public double skillCastCount { get; set; }
        public double skillHitCount { get; set; }
        public double monsterKillCount { get; set; }
        public double supportScore { get; set; }
        public double harmCount { get; set; }
        public double harmDamage { get; set; }

        public DpsPlayer()
        {
            name = string.Empty;
        }
    }

    public sealed class DpsState
    {
        public bool ok { get; set; }
        public string status { get; set; }
        public string message { get; set; }
        public int processId { get; set; }
        public int pid
        {
            get { return processId; }
            set { processId = value; }
        }
        public int monsterCount { get; set; }
        public bool hasMonsters { get; set; }
        public bool roomStateKnown { get; set; }
        public string timerState { get; set; }
        public int battleType { get; set; }
        public double totalDamage { get; set; }
        public double trackedDamage { get; set; }
        public double elapsedSec { get; set; }
        public double dps { get; set; }
        public double baseTotal { get; set; }
        public string dungeonName { get; set; }
        public string difficulty { get; set; }
        public string updatedAt { get; set; }
        public List<DpsPlayer> players { get; set; }

        public DpsState()
        {
            status = string.Empty;
            message = string.Empty;
            timerState = string.Empty;
            dungeonName = string.Empty;
            difficulty = string.Empty;
            updatedAt = string.Empty;
            players = new List<DpsPlayer>();
        }

        public static DpsState Offline(string message)
        {
            DpsState state = new DpsState();
            state.ok = false;
            state.status = "backend_offline";
            state.message = message ?? "DPS 后端未连接";
            return state;
        }

        public static DpsState Waiting(string message)
        {
            DpsState state = new DpsState();
            state.ok = false;
            state.status = "waiting";
            state.message = message ?? "未检测到 DNFC，启动游戏后会自动连接";
            return state;
        }

        public static DpsState Disabled(string message)
        {
            DpsState state = new DpsState();
            state.ok = false;
            state.status = "disabled";
            state.message = message ?? "DPS 已关闭，按 F12 或点击“开启 DPS”重新开启";
            return state;
        }
    }
}
