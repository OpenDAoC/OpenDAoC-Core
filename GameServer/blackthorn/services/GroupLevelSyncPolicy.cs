using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// Rules governing the effective level every member of a level synced group is held at.
    /// </summary>
    public static class GroupLevelSyncPolicy
    {
        public const byte MinimumSyncLevel = 10;

        public enum SyncAdjustment
        {
            None,
            FreshActivation,
            Rising,
            Falling,
            Remove
        }

        /// <summary>
        /// The level the whole group syncs to: the lowest real level present, never below <see cref="MinimumSyncLevel"/>.
        /// Returns 0 when there is nothing to sync (fewer than two members).
        /// </summary>
        public static byte ComputeSyncTargetLevel(IEnumerable<byte> memberRealLevels)
        {
            if (memberRealLevels == null)
                return 0;

            int count = 0;
            byte lowest = byte.MaxValue;

            foreach (byte level in memberRealLevels)
            {
                count++;

                if (level < lowest)
                    lowest = level;
            }

            if (count < 2)
                return 0;

            return Math.Max(lowest, MinimumSyncLevel);
        }

        /// <summary>
        /// The level a single member should be downleveled to, or 0 if they should not be downleveled at all.
        /// </summary>
        public static byte GetMemberTarget(byte memberRealLevel, byte syncTargetLevel)
        {
            return syncTargetLevel > 0 && syncTargetLevel < memberRealLevel ? syncTargetLevel : (byte) 0;
        }

        public static SyncAdjustment Classify(byte currentDownLevelTo, byte memberTarget)
        {
            if (currentDownLevelTo == 0)
                return memberTarget == 0 ? SyncAdjustment.None : SyncAdjustment.FreshActivation;

            if (memberTarget == 0)
                return SyncAdjustment.Remove;

            if (memberTarget > currentDownLevelTo)
                return SyncAdjustment.Rising;

            return memberTarget < currentDownLevelTo ? SyncAdjustment.Falling : SyncAdjustment.None;
        }
    }
}
