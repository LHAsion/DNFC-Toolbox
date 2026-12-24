using System;

namespace Dnfclf
{
    internal static class DpsModePolicy
    {
        public static bool IsDungeonActive(DpsState state)
        {
            if (state == null || !state.ok)
                return false;

            string status = (state.status ?? string.Empty).Trim();
            if (status.Equals("disabled", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("backend_offline", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("waiting", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("starting", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("idle", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("inactive", StringComparison.OrdinalIgnoreCase))
            {
                // 城镇与大厅以等待状态为准，不使用房间怪物列表判断位置。
                return false;
            }

            if (status.Equals("live", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("active", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("combat", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string timer = (state.timerState ?? string.Empty).Trim();
            if (timer.Equals("running", StringComparison.OrdinalIgnoreCase))
                return true;

            return !double.IsNaN(state.totalDamage) &&
                !double.IsInfinity(state.totalDamage) &&
                state.totalDamage > 0;
        }
    }
}
