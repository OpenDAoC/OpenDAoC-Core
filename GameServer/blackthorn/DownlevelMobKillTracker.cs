using System;
using System.Collections.Generic;
using System.Threading;

namespace DOL.GS
{
    public sealed class DownlevelMobKillTracker
    {
        public const int FreeKillCount = 30;
        public const int MaximumPenaltyPercent = 80;

        private readonly Dictionary<string, int> _killCounts = new(StringComparer.OrdinalIgnoreCase);
        private readonly Lock _lock = new();

        public int RecordKillAndGetPenaltyPercent(string mobTypeKey)
        {
            if (string.IsNullOrEmpty(mobTypeKey))
                return 0;

            int killCount;

            lock (_lock)
            {
                _killCounts.TryGetValue(mobTypeKey, out killCount);
                killCount++;
                _killCounts[mobTypeKey] = killCount;
            }

            return GetPenaltyPercentForKillCount(killCount);
        }

        public static int GetPenaltyPercentForKillCount(int killCount)
        {
            if (killCount <= FreeKillCount)
                return 0;

            int penaltyPercent = killCount - FreeKillCount;
            return penaltyPercent > MaximumPenaltyPercent ? MaximumPenaltyPercent : penaltyPercent;
        }

        public static long ApplyPenalty(long experience, int penaltyPercent)
        {
            if (experience <= 0 || penaltyPercent <= 0)
                return experience;

            if (penaltyPercent >= MaximumPenaltyPercent)
                penaltyPercent = MaximumPenaltyPercent;

            return experience * (100 - penaltyPercent) / 100;
        }

        public static string GetMobTypeKey(GameNPC npc)
        {
            if (npc == null)
                return string.Empty;

            if (!string.IsNullOrEmpty(npc.Name))
                return npc.Name;

            if (!string.IsNullOrEmpty(npc.LootListID))
                return npc.LootListID;

            if (!string.IsNullOrEmpty(npc.PackageID))
                return npc.PackageID;

            return npc.NPCTemplate?.TemplateId.ToString() ?? string.Empty;
        }

        public static bool IsPlayerActivelyDownleveled(GamePlayer player)
        {
            return player != null
                && player.DownLevelTo > 0
                && player.DownLevelTo < player.Level;
        }
    }
}
