using System;
using System.Collections.Concurrent;
using System.Linq;
using Blackthorn.GS.QuestDirector;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.MapFog
{
    /// <summary>
    /// The bonus for charting a zone's regions, in two parts, each paid once per character per zone:
    /// experience and money once half the regions are revealed, Veil Dust once all of them are.
    ///
    /// The experience and money are priced like one long Quest Director quest
    /// (QuestDirectorRewardCalculator): experience is a full quest cap (60% of a level up to 15,
    /// sliding to 40% at 20, at most 1.5 bubbles of the player's level from 40 and 1 bubble from 45), money is <see cref="CompletionUnits"/> units of quest money. Both are
    /// priced at the lower of the player's level and the zone's level (see <see cref="ZoneLevel"/>)
    /// plus a few levels, so a player anywhere in a zone's range is paid at their own level, but
    /// charting a starter zone at 50 pays a starter zone's gold, not a level 50 quest's.
    ///
    /// The Veil Dust is <see cref="VeilDustFor"/>. It falls with level, as every Veil Dust source does
    /// (monsters drop it at 10% of kills at level 10 down to 1% at 40, chests hold more at low levels).
    /// </summary>
    public static class MapFogRewards
    {
        /// <summary>Quest work units the money is priced at (a long quest).</summary>
        public const double CompletionUnits = 20;

        /// <summary>Levels above <see cref="ZoneLevel"/> still priced as the zone.</summary>
        public const int ZoneLevelAllowance = 3;

        /// <summary>From this player level the experience is capped at <see cref="HighLevelMaxShareOfLevel"/>.</summary>
        public const int HighLevelCapFrom = 40;

        /// <summary>From this player level the cap drops to <see cref="TopLevelMaxShareOfLevel"/>.</summary>
        public const int TopLevelCapFrom = 45;

        /// <summary>
        /// Most of the player's own level one zone may pay from <see cref="HighLevelCapFrom"/> up: 1.5 bubbles.
        /// A full quest cap per zone let a level 46 chart a dozen frontier zones to 50 in an hour.
        /// </summary>
        public const double HighLevelMaxShareOfLevel = 0.15;

        /// <summary>Most of the player's own level one zone may pay from <see cref="TopLevelCapFrom"/> up: 1 bubble.</summary>
        public const double TopLevelMaxShareOfLevel = 0.10;

        /// <summary>The cap on one zone's experience as a share of the player's own level (no cap below 40).</summary>
        public static double MaxShareOfOwnLevel(int playerLevel) =>
            playerLevel >= TopLevelCapFrom ? TopLevelMaxShareOfLevel
            : playerLevel >= HighLevelCapFrom ? HighLevelMaxShareOfLevel
            : double.PositiveInfinity;

        private static readonly ConcurrentDictionary<ushort, int> ZoneLevels = new();

        public readonly record struct Reward(int Level, long Experience, long Money, int VeilDust);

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

            if (playerLevel >= HighLevelCapFrom)
            {
                int ownSpanLevel = Math.Min(playerLevel, GamePlayer.MAX_LEVEL - 1);
                long ownSpan = GamePlayer.GetExperienceAmountForLevel(ownSpanLevel) - GamePlayer.GetExperienceAmountForLevel(ownSpanLevel - 1);
                experience = Math.Min(experience, (long)(ownSpan * MaxShareOfOwnLevel(playerLevel)));
            }

            long money = (long)(CompletionUnits * QuestDirectorRewardCalculator.MobCoinDrop(level) * moneyDrop * QuestDirectorRewardCalculator.MoneyPerUnit);
            return new Reward(level, experience, money, VeilDustFor(level));
        }

        /// <summary>Veil Dust for charting a zone priced at <paramref name="priceLevel"/>: fewer the higher it is, like every dust source.</summary>
        public static int VeilDustFor(int priceLevel) => priceLevel <= 20 ? 20 : priceLevel <= 35 ? 15 : 10;

        /// <summary>Share of a zone's monsters at or below its <see cref="ZoneLevel"/>.</summary>
        public const double ZoneLevelPercentile = 0.9;

        /// <summary>
        /// The top of the zone's level range: the level 90% of its hostile monsters are at or below (0
        /// when it has none). Not the median, because most zones span 15-20 levels and the median sits
        /// at the low end: a level 23 in a 10-30 zone would be paid like a level 15. Measured once per zone, but a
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

            int top = levels[Math.Min(levels.Length - 1, (int)(levels.Length * ZoneLevelPercentile))];
            ZoneLevels[zone.ID] = top;
            return top;
        }

        /// <summary>
        /// Pays whichever part of the bonus this reveal earned: the experience and money at half the
        /// regions, the Veil Dust at all of them (both at once if a reveal jumps that far). Safe to call
        /// after any reveal.
        /// </summary>
        public static bool TryGrant(BTPlayer player, Zone zone)
        {
            PlayerMapFog fog = player?.MapFogState;
            if (fog == null || zone == null)
            {
                return false;
            }

            bool halfway = fog.TryClaimHalfway(zone.ID);
            bool complete = fog.TryClaimCompletion(zone.ID);
            if (!halfway && !complete)
            {
                return false;
            }

            Reward reward = Price(player.Level, ZoneLevel(zone), ServerProperties.Properties.MONEY_DROP);
            MapFogStorage.Save(fog); // the claims are written with the payout, before anything else can fail

            if (halfway)
            {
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
                if (!complete)
                {
                    player.Out.SendMessage($"You have charted half of {zone.Description}!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                }

                player.Out.SendMessage($"Half the territories of {zone.Description} are on your map: {paid}. Chart them all for {reward.VeilDust} {KeepReforgeService.VeilDustName}.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            if (complete)
            {
                int veilDust = GiveVeilDust(player, reward.VeilDust);
                player.Out.SendMessage($"You have charted all of {zone.Description}!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage(veilDust > 0
                        ? $"Every territory of {zone.Description} is on your map: {veilDust} {KeepReforgeService.VeilDustName}."
                        : $"Every territory of {zone.Description} is on your map.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            return true;
        }

        /// <summary>
        /// Gives the dust: as much as the backpack holds, one stack at a time, and the rest at the
        /// player's feet, because the claim is already saved and must not lose it. Downlevelled
        /// players earn none, as with monsters.
        /// </summary>
        private static int GiveVeilDust(BTPlayer player, int count)
        {
            if (count <= 0 || !VeilDustLootGen.CanEarnVeilDust(player))
            {
                return 0;
            }

            if (KeepReforgeService.TryGiveFrontierResource(player, EFrontierResource.VeilDust, count, out int given))
            {
                return given;
            }

            DbItemTemplate template = KeepReforgeService.EnsureFrontierResourceTemplate(EFrontierResource.VeilDust);
            if (template == null)
            {
                return 0;
            }

            // Did not fit in one go: a nearly full pack, or a template that stacks small.
            int stack = Math.Max(1, template.MaxCount);
            int carried = 0;
            while (carried < count)
            {
                int n = Math.Min(stack, count - carried);
                // AddTemplate cannot place a template whose stack size is unset (0): one per slot then.
                bool added = template.MaxCount > 1
                    ? player.Inventory.AddTemplate(NewDust(template, n), n, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                    : player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, NewDust(template, n));
                if (!added)
                {
                    break;
                }

                carried += n;
            }

            int dropped = 0;
            while (carried + dropped < count)
            {
                int n = Math.Min(stack, count - carried - dropped);
                if (player.CreateItemOnTheGround(NewDust(template, n)) == null)
                {
                    break;
                }

                dropped += n;
            }

            if (dropped > 0)
            {
                player.Out.SendMessage($"Your backpack is full: {dropped} {KeepReforgeService.VeilDustName} lies at your feet.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            return carried + dropped;
        }

        private static GameInventoryItem NewDust(DbItemTemplate template, int count)
        {
            GameInventoryItem item = GameInventoryItem.Create(template);
            item.Count = count;
            item.Creator = KeepReforgeService.GatherResourceCreator;
            return item;
        }
    }
}
