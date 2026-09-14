using System;

namespace DOL.GS
{
    public static class LevelExperienceRewardCalculator
    {
        public const double CapFraction = 0.5;
        public const double TaperStartFraction = 0.5;
        public const double MinimumTaperMultiplier = 0.3;
        public const double UncappedMinimumTaperMultiplier = 0.6;

        public static long ApplyUncappedTaper(long reward, long experienceForLevel, long rewardedThisLevel)
        {
            if (reward <= 0 || experienceForLevel <= 0)
                return 0;

            long alreadyRewarded = Math.Max(0, rewardedThisLevel);
            long taperStartsAt = (long)(experienceForLevel * TaperStartFraction);
            if (alreadyRewarded < taperStartsAt)
                return reward;

            long taperRange = Math.Max(1, experienceForLevel - taperStartsAt);
            double taperProgress = Math.Clamp((double)(alreadyRewarded - taperStartsAt) / taperRange, 0, 1);
            double multiplier = 1 - ((1 - UncappedMinimumTaperMultiplier) * taperProgress);
            return Math.Max(1, (long)Math.Round(reward * multiplier));
        }

        public static bool IsCapReached(long experienceForLevel, long rewardedThisLevel)
        {
            return experienceForLevel <= 0 || GetRemaining(experienceForLevel, rewardedThisLevel) <= 0;
        }

        private static long GetRemaining(long experienceForLevel, long rewardedThisLevel)
        {
            long maximumThisLevel = (long)(experienceForLevel * CapFraction);
            return maximumThisLevel - Math.Max(0, rewardedThisLevel);
        }

        public static long Apply(long reward, long experienceForLevel, long rewardedThisLevel, out bool capReached)
        {
            capReached = false;
            if (reward <= 0 || experienceForLevel <= 0)
                return 0;

            long maximumThisLevel = (long)(experienceForLevel * CapFraction);
            long alreadyRewarded = Math.Max(0, rewardedThisLevel);
            long remaining = GetRemaining(experienceForLevel, rewardedThisLevel);
            if (remaining <= 0)
            {
                capReached = true;
                return 0;
            }

            long taperStartsAt = (long)(maximumThisLevel * TaperStartFraction);
            if (alreadyRewarded >= taperStartsAt)
            {
                long taperRange = Math.Max(1, maximumThisLevel - taperStartsAt);
                double taperProgress = Math.Clamp((double)(alreadyRewarded - taperStartsAt) / taperRange, 0, 1);
                double multiplier = 1 - ((1 - MinimumTaperMultiplier) * taperProgress);
                reward = Math.Max(1, (long)Math.Round(reward * multiplier));
            }

            if (reward > remaining)
            {
                reward = remaining;
                capReached = true;
            }

            return reward;
        }
    }
}
