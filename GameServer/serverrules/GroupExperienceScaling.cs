using System;

namespace DOL.GS.ServerRules
{
    /// <summary>
    /// Calculates the per-player share of a monster's experience for an eligible
    /// group. Solo rewards are unchanged. Groups of two through eight lose nine
    /// percentage points of the monster's value per eligible contributor.
    /// </summary>
    public static class GroupExperienceScaling
    {
        public static readonly double[] DefaultFactors =
        {
            1.00,
            0.82,
            0.73,
            0.64,
            0.55,
            0.46,
            0.37,
            0.28
        };

        public static double GetFactor(int eligiblePlayerCount, double[] configuredFactors)
        {
            if (eligiblePlayerCount <= 1)
                return 1.0;

            if (eligiblePlayerCount > 8)
                return 1.0 / eligiblePlayerCount;

            if (configuredFactors == null || configuredFactors.Length < eligiblePlayerCount)
                return DefaultFactors[eligiblePlayerCount - 1];

            return Math.Clamp(configuredFactors[eligiblePlayerCount - 1], 0.0, 1.0);
        }

        public static long Scale(long mobExperienceValue, int eligiblePlayerCount, double[] configuredFactors)
        {
            if (mobExperienceValue <= 0)
                return 0;

            return (long)Math.Floor(mobExperienceValue * GetFactor(eligiblePlayerCount, configuredFactors));
        }
    }
}
