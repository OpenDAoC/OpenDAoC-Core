using System;
using System.Collections.Concurrent;
using System.Linq;
using Blackthorn.GS.QuestDirector;
using DOL.GS.PacketHandler;

namespace DOL.GS.MapFog
{
    /// <summary>
    /// The bonus for revealing every region of a zone, paid once per character per zone.
    ///
    /// It is priced like one long Quest Director quest (QuestDirectorRewardCalculator): experience is
    /// a full quest cap (60% of a level up to 15, sliding to 40% at 20), money is
    /// <see cref="CompletionUnits"/> units of quest money. Both are priced at the lower of the
    /// player's level and the zone's own level (its typical monster plus a few levels), so charting a
    /// starter zone at 50 pays a starter zone's gold, not a level 50 quest's.
    /// </summary>
    public static class MapFogRewards
    {
        /// <summary>Quest work units the money is priced at (a long quest).</summary>
        public const double CompletionUnits = 20;

        /// <summary>Levels above the zone's median monster still priced as the zone.</summary>
        public const int ZoneLevelAllowance = 3;

        private static readonly ConcurrentDictionary<ushort, int> ZoneLevels = new();

        public readonly record struct Reward(int Level, long Experience, long Money);

        /// <summary>The level a zone's bonus is priced at for a player of <paramref name="playerLevel"/>.</summary>
        public static int PriceLevel(int playerLevel, int zoneLevel)
        {
            int level = zoneLevel > 0 ? Math.Min(playerLevel, zoneLevel + ZoneLevelAllowance) : playerLevel;
            return Math.Clamp(level, 1, GamePlayer.MAX_LEVEL);
        }

        public static Reward Price(int playerLevel, int zoneLevel, double moneyDrop)
        {
            int level = PriceLevel(playerLevel, zoneLevel);
            int spanLevel = Math.Min(level, GamePlayer.MAX_LEVEL - 1);
            long span = GamePlayer.GetExperienceAmountForLevel(spanLevel) - GamePlayer.GetExperienceAmountForLevel(spanLevel - 1);
            long experience = (long)(span * QuestDirectorRewardCalculator.MaxShareOfLevelAt(level));
            long money = (long)(CompletionUnits * QuestDirectorRewardCalculator.MobCoinDrop(level) * moneyDrop * QuestDirectorRewardCalculator.MoneyPerUnit);
            return new Reward(level, experience, money);
        }

        /// <summary>
        /// Median level of the zone's hostile monsters (0 when it has none). Measured once per zone, but a
        /// zone with no monsters yet (spawns not loaded) is measured again next time instead of being
        /// cached as 0, which would price the bonus at the player's own level.
        /// </summary>
        public static int ZoneLevel(Zone zone)
        {
            if (zone == null) return 0;
            if (ZoneLevels.TryGetValue(zone.ID, out int cached)) return cached;

            int[] levels = WorldMgr.GetAllNPCs()
                .Where(npc => MapTerritoryInfo.IsZoneMonster(npc, zone.ID))
                .Select(npc => (int)npc.Level)
                .OrderBy(level => level)
                .ToArray();
            if (levels.Length == 0) return 0;

            int median = levels[levels.Length / 2];
            ZoneLevels[zone.ID] = median;
            return median;
        }

        /// <summary>Pays the bonus if this reveal completed the zone. Safe to call after any reveal.</summary>
        public static bool TryGrant(BTPlayer player, Zone zone)
        {
            PlayerMapFog fog = player?.MapFogState;
            if (fog == null || zone == null || !fog.TryClaimCompletion(zone.ID))
            {
                return false;
            }

            Reward reward = Price(player.Level, ZoneLevel(zone), ServerProperties.Properties.MONEY_DROP);
            MapFogStorage.Save(fog); // the claim is written with the payout, before anything else can fail

            player.Out.SendMessage($"You have charted all of {zone.Description}!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            bool experience = reward.Experience > 0 && player.GainXP && player.Level < GamePlayer.MAX_LEVEL;
            if (experience)
            {
                player.GainExperience(eXPSource.Quest, reward.Experience);
            }

            if (reward.Money > 0)
            {
                player.AddMoney(EMoneySource.Exploration, reward.Money);
            }

            string paid = experience
                ? $"{reward.Experience:N0} experience and {Money.GetString(reward.Money)}"
                : Money.GetString(reward.Money);
            player.Out.SendMessage($"Every territory of {zone.Description} is on your map. Zone completion bonus: {paid}.",
                eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            return true;
        }
    }
}
