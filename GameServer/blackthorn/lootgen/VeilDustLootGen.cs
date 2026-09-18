using System;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;

namespace DOL.GS
{
    /// <summary>
    /// Drops Veil Dust, the mainland keep forge resource, from any monster in the world. It is a
    /// global generator rather than a loot template row so every monster qualifies without a
    /// LootTemplate entry. The roll is against the highest level player the kill rewards: a
    /// monster that is grey to them drops nothing, and the chance falls with monster level while
    /// named monsters keep dropping it further up.
    /// </summary>
    public class VeilDustLootGen : LootGeneratorBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static volatile DbItemTemplate _template;
        // Set once the template has been looked for and found missing, so a database without the
        // row does not cost a query and an error line on every qualifying kill.
        private static volatile bool _templateMissing;

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            _template = KeepReforgeService.EnsureFrontierResourceTemplate(EFrontierResource.VeilDust);
            _templateMissing = _template == null;
            if (_templateMissing)
                log.Error($"Veil Dust template {KeepReforgeService.VeilDustTemplateId} could not be ensured; it will not drop.");
        }

        private static DbItemTemplate Template
        {
            get
            {
                if (_template != null || _templateMissing)
                    return _template;

                _template = KeepReforgeService.EnsureFrontierResourceTemplate(EFrontierResource.VeilDust);
                _templateMissing = _template == null;
                return _template;
            }
        }

        /// <summary>Percent chance a monster of this level drops Veil Dust, or 0 when it never does.</summary>
        public static int GetDropChancePercent(int mobLevel, bool isNamed)
        {
            if (mobLevel <= 10)
                return isNamed ? 15 : 5;
            if (mobLevel <= 20)
                return isNamed ? 10 : 3;
            if (mobLevel <= 30)
                return isNamed ? 5 : 1;
            if (!isNamed)
                return 0;
            if (mobLevel <= 40)
                return 3;
            if (mobLevel <= 50)
                return 1;

            return 0;
        }

        /// <summary>
        /// How much Veil Dust a chest that came from a monster of this level always holds. A chest
        /// with no known source level pays the minimum rather than the low level maximum.
        /// </summary>
        public static int GetChestRewardCount(int mobLevel)
        {
            if (mobLevel <= 0)
                return 1;
            if (mobLevel < 10)
                return 3;
            if (mobLevel < 20)
                return 2;

            return 1;
        }

        /// <summary>
        /// The guaranteed Veil Dust that comes alongside a chest's own reward. A full backpack is
        /// reported to the player and nothing is given.
        /// </summary>
        public static int GiveChestReward(GamePlayer player, int mobLevel)
        {
            if (player == null)
                return 0;

            int count = GetChestRewardCount(mobLevel);
            if (!KeepReforgeService.TryGiveFrontierResource(player, EFrontierResource.VeilDust, count, out int given))
                return 0;

            player.Out.SendMessage(
                given == 1 ? $"You find 1 {KeepReforgeService.VeilDustName} in the chest." : $"You find {given} {KeepReforgeService.VeilDustName} in the chest.",
                PacketHandler.eChatType.CT_Loot,
                PacketHandler.eChatLoc.CL_SystemWindow);
            return given;
        }

        public override LootList GenerateLoot(GameNPC mob, GameObject killer)
        {
            LootList loot = base.GenerateLoot(mob, killer);

            try
            {
                if (mob == null)
                    return loot;

                int chance = GetDropChancePercent(mob.Level, mob.IsNamed);
                if (chance <= 0)
                    return loot;

                GamePlayer player = GetHighestLevelRewardedPlayer(mob, killer);
                if (player == null || player.IsObjectGreyCon(mob))
                    return loot;

                if (!Util.Chance(chance))
                    return loot;

                DbItemTemplate template = Template;
                if (template != null)
                    loot.AddFixed(template, 1);
            }
            catch (Exception ex)
            {
                log.Error($"Error rolling Veil Dust for {mob?.Name}", ex);
            }

            return loot;
        }

        /// <summary>
        /// The highest level player among those the kill rewards, falling back to the killer (or
        /// the killer pet's owner) when nobody gained experience.
        /// </summary>
        private static GamePlayer GetHighestLevelRewardedPlayer(GameNPC mob, GameObject killer)
        {
            GamePlayer highest = null;

            lock (mob.XpGainersLock)
            {
                foreach (GameObject gainer in mob.XPGainers.Keys)
                {
                    GamePlayer candidate = ResolvePlayer(gainer);
                    if (candidate != null && (highest == null || candidate.Level > highest.Level))
                        highest = candidate;
                }
            }

            return highest ?? ResolvePlayer(killer);
        }

        private static GamePlayer ResolvePlayer(GameObject source)
        {
            if (source is GamePlayer player)
                return player;

            if (source is GameNPC npc && npc.Brain is IControlledBrain brain)
                return brain.GetPlayerOwner();

            return null;
        }
    }
}
