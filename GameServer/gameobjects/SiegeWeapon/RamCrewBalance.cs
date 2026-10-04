using System;

namespace DOL.GS
{
    internal static class RamCrewBalance
    {
        private static readonly int[] Capacities = { 2, 6, 8, 12 };
        private static readonly int[] Thresholds = { 2, 4, 5, 7 };
        private static readonly int[] ThresholdDamage = { 600, 1250, 1463, 1675 };
        private static readonly int[] FullDamage = { 600, 1250, 1860, 2580 };

        public static int GetDamage(int level, int riders)
        {
            int tier = level is >= 0 and <= 3 ? level : 0;
            riders = Math.Clamp(riders, 0, Capacities[tier]);
            int threshold = Thresholds[tier];
            if (riders <= threshold)
                return 300 + (ThresholdDamage[tier] - 300) * riders / threshold;

            return ThresholdDamage[tier] + (FullDamage[tier] - ThresholdDamage[tier])
                * (riders - threshold) / (Capacities[tier] - threshold);
        }

        public static int GetReloadDelay(int level, int riders)
        {
            int tier = level is >= 0 and <= 3 ? level : 0;
            riders = Math.Clamp(riders, 0, Capacities[tier]);
            // Round the final delay down to milliseconds, matching the proposed DPS table.
            return (int)((long)(14000 + tier * 1000) * Capacities[tier]
                - 10000L * riders) / Capacities[tier];
        }
    }
}
