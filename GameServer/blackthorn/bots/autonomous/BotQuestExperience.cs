using System;

namespace DOL.GS.Bots
{
    /// <summary>Recent actual hunting XP, including time spent resting between pulls.</summary>
    internal sealed class BotHuntingExperience
    {
        private const int BucketMilliseconds = 10_000;
        private const int BucketCount = 30;
        private readonly long[] _epochs = new long[BucketCount];
        private readonly long[] _experience = new long[BucketCount];
        private readonly long[] _milliseconds = new long[BucketCount];

        // Only the party's game-loop tick writes these buckets; XP awards are handed over atomically.
        public void Add(long experience, long milliseconds, long now)
        {
            long epoch = now / BucketMilliseconds;
            int index = (int)(epoch % BucketCount);
            if (_epochs[index] != epoch)
            {
                _epochs[index] = epoch;
                _experience[index] = 0;
                _milliseconds[index] = 0;
            }
            _experience[index] += Math.Max(0, experience);
            _milliseconds[index] += Math.Max(0, milliseconds);
        }

        public double PerMemberPerMinute(long now, int members)
        {
            long epoch = now / BucketMilliseconds;
            long experience = 0, milliseconds = 0;
            for (int i = 0; i < BucketCount; i++)
            {
                if (_epochs[i] > epoch || epoch - _epochs[i] >= BucketCount) continue;
                experience += _experience[i];
                milliseconds += _milliseconds[i];
            }
            return milliseconds < 30_000 ? double.NaN
                : experience * 60_000.0 / milliseconds / Math.Max(1, members);
        }
    }

    internal static class BotQuestExperience
    {
        // Initial estimates until actual hunting awards provide a rate. Travel gets a detour allowance.
        public static double PerMinute(double reward, double combatExperience, double workSeconds,
            double travelDistance, double speed)
            => (reward + combatExperience) * 60 / Math.Max(10, workSeconds + travelDistance * 1.3 / Math.Max(1, speed));

        public static bool PreferQuest(double questPerMinute, double huntingPerMinute)
            => questPerMinute > 0 && questPerMinute >= huntingPerMinute;
    }
}
