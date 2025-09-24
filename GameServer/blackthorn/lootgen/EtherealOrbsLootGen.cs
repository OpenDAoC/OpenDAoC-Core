using DOL.AI.Brain;
using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.Events;
using log4net;
using System.Reflection;
using DOL.GS.SpamMob;

namespace DOL.GS
{
    public class EtherealOrbsLootGen : LootGeneratorBase
    {
        public static List<DbItemTemplate> Orbs = new List<DbItemTemplate>();

        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Orbs = GameServer.Database
                .SelectObjects<DbItemTemplate>(DB.Column("PackageID").IsEqualTo("ethereal_orbs"))
                .ToList().Where(A => !A.Id_nb.StartsWith("rare_")).ToList();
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

                int killedcon = (int)player.GetCharacterConLevel(mob);

                //grey con dont drop loot
                if (killedcon <= -3)
                {
                    return loot;
                }

                int chance = 5;

                switch (killedcon)
                {
                    case -2: //green
                        chance = 7; 
                        break;
                    case -1: //blue
                        chance = 11; 
                        break;
                    case 0: //yellow
                        chance = 13;
                        break;
                    case 1: //orange
                        chance = 15;
                        break;
                    case 2: //red
                        chance = 18;
                        break;
                    case 3: //purp
                        chance = 23;
                        break;
                }

                if (!Util.Chance(chance))
                    return loot;

                // Weighted random selection for orb type
                int roll = Util.Random(1, 100);
                string type;
                if (roll <= 60)
                    type = "armor";
                else if (roll <= 90)
                    type = "weaponry";
                else
                    type = "jewelry";
                
                // Filter orbs by type and pick a random one
                var filteredOrbs = Orbs.Where(o => o.Id_nb.Contains($"{type}")).ToList();
                DbItemTemplate item = filteredOrbs.OrderBy(_ => Guid.NewGuid()).FirstOrDefault();
                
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
