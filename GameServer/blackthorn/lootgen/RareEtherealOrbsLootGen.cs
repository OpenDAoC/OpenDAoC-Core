using DOL.AI.Brain;
using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using log4net;
using System.Reflection;
using DOL.GS.SpamMob;
using DOL.GS.Keeps;

namespace DOL.GS
{
    public class RareEtherealOrbsLootGen : LootGeneratorBase
    {
        public static List<DbItemTemplate> Orbs = new List<DbItemTemplate>();

        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Orbs = GameServer.Database
                .SelectObjects<DbItemTemplate>(DB.Column("PackageID").IsEqualTo("ethereal_orbs"))
                .ToList().Where(A => A.Id_nb.StartsWith("rare_")).ToList();

            GameEventMgr.AddHandler(GameLivingEvent.EnemyKilled, OnEnemyKilled);
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            GameEventMgr.RemoveHandler(GameLivingEvent.EnemyKilled, OnEnemyKilled);
        }

        /// <summary>
        /// Handles enemy player kills: grants a <see cref="ThidrankirelicXP.ORB_CHANCE_PLAYER"/>%
        /// orb drop when the killer's group carries the Thidranki relic.
        /// Mob-kill orb drops are handled by <see cref="GenerateLoot"/>.
        /// </summary>
        private static void OnEnemyKilled(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is not GamePlayer killer || args is not EnemyKilledEventArgs killArgs)
                return;

            if (killArgs.Target is not GamePlayer victim)
                return;

            if (killer.CurrentRegionID != OldThidranki.RegionId || victim.CurrentRegionID != OldThidranki.RegionId)
                return;

            if (!GroupHasRelic(killer))
                return;

            if (!Util.Chance(ThidrankirelicXP.ORB_CHANCE_PLAYER))
                return;

            if (Orbs == null || Orbs.Count == 0)
                return;

            DbItemTemplate orbTemplate = Orbs[Util.Random(Orbs.Count - 1)];
            DbInventoryItem invItem = GameInventoryItem.Create(orbTemplate);
            if (killer.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invItem))
                killer.Out.SendMessage($"The {ThidrankirelicXP.RELIC_DISPLAY_NAME} grants you a {invItem.Name}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            else
                killer.Out.SendMessage($"Your inventory is full! The {invItem.Name} was lost.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static bool GroupHasRelic(GamePlayer player)
        {
            if (player.TempProperties.GetProperty<ThidrankirelicXP>(ThidrankirelicXP.RELIC_CARRIER_PROPERTY) != null)
                return true;

            if (player.Group == null)
                return false;

            foreach (GamePlayer member in player.Group.GetPlayersInTheGroup())
            {
                if (member.TempProperties.GetProperty<ThidrankirelicXP>(ThidrankirelicXP.RELIC_CARRIER_PROPERTY) != null)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Generate loot for given mob
        /// </summary>
        /// <param name="mob"></param>
        /// <param name="killer"></param>
        /// <returns></returns>
        public override LootList GenerateLoot(GameNPC mob, GameObject killer)
        {
            LootList loot = base.GenerateLoot(mob, killer);

            try
            {
                GamePlayer player = killer as GamePlayer;
                if (killer is GameNPC && ((GameNPC)killer).Brain is IControlledBrain)
                {
                    player = ((ControlledMobBrain)((GameNPC)killer).Brain).GetPlayerOwner();
                }

                if (player == null)
                {
                    return loot;
                }

                int killedcon = (int)player.GetConLevel(mob);

                //grey con dont drop loot
                if (killedcon <= -3)
                {
                    return loot;
                }

                if (Orbs == null || Orbs.Count == 0)
                {
                    return loot;
                }

                int chance = 1;

                switch (killedcon)
                {
                    case -2: //green
                        chance = 1;
                        break;
                    case -1: //blue
                        chance = 4;
                        break;
                    case 0: //yellow
                        chance = 6;
                        break;
                    case 1: //orange
                        chance = 7;
                        break;
                    case 2: //red
                        chance = 10;
                        break;
                    case 3: //purp
                        chance = 12;
                        break;
                }

                bool isThidrankiKeepGuard = mob is GameKeepGuard && mob.CurrentZone is { ID: OldThidranki.ZoneId };
                bool isThidrankiKeepLord = isThidrankiKeepGuard && mob is GuardLord;

                if (isThidrankiKeepLord)
                {
                    loot.AddFixed(Orbs[Util.Random(Orbs.Count - 1)], 1);
                }
                else if (isThidrankiKeepGuard)
                    chance *= 2;

                // Thidranki relic: additive bonus on mob kills.
                if (GroupHasRelic(player))
                    chance += ThidrankirelicXP.ORB_CHANCE_MOB;

                if (!isThidrankiKeepLord && !Util.Chance(chance))
                    return loot;

                if (!isThidrankiKeepLord)
                {
                    DbItemTemplate item = Orbs.OrderBy(a => System.Guid.NewGuid().ToString()).FirstOrDefault();
                    loot.AddFixed(item, 1);
                }
            }
            catch
            {
                return loot;
            }

            return loot;
        }
    }
}
