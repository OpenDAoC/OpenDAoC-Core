using DOL.AI.Brain;
using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.Events;
using log4net;
using System.Reflection;
using DOL.GS.SpamMob;
using DOL.GS.Keeps;

namespace DOL.GS
{
    public class RareEtherealOrbsLootGen : LootGeneratorBase
    {
        /// </summary>
        private static readonly ILog log = LogManager.GetLogger(
            MethodBase.GetCurrentMethod().DeclaringType
        );
        public static List<ItemTemplate> Orbs = new List<ItemTemplate>();

        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Orbs = GameServer.Database
                .SelectObjects<ItemTemplate>(DB.Column("PackageID").IsEqualTo("ethereal_orbs"))
                .ToList().Where(A => A.Id_nb.StartsWith("rare_")).ToList();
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
                    player = ((ControlledNpcBrain)((GameNPC)killer).Brain).GetPlayerOwner();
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

                int chance = 1;

                switch (killedcon)
                {
                    case -2: //green
                        chance = 3;
                        break;
                    case -1: //blue
                        chance = 7;
                        break;
                    case 0: //yellow
                        chance = 12;
                        break;
                    case 1: //orange
                        chance = 15;
                        break;
                    case 2: //red
                        chance = 20;
                        break;
                    case 3: //purp
                        chance = 25;
                        break;
                }

                if (mob is GameGuard)
                {
                    chance += 20;
                }
                if (mob is GuardLord)
                {
                    chance = 100;
                    foreach (var orb in Orbs)
                    {
                        ItemTemplate item2 = Orbs.OrderBy(a => System.Guid.NewGuid().ToString()).FirstOrDefault();
                        loot.AddFixed(item2, Util.Random(1, 2));
                    }
                }
                if (!Util.Chance(chance))
                    return loot;

                ItemTemplate item = Orbs.OrderBy(a => System.Guid.NewGuid().ToString()).FirstOrDefault();
                loot.AddFixed(item, 1);
            }
            catch
            {
                return loot;
            }

            return loot;
        }
    }
}
