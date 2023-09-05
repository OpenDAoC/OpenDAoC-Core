using DOL.AI.Brain;
using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.Events;

namespace DOL.GS
{

    public class TrashlootLootGen : LootGeneratorBase
    {


        public static List<ItemTemplate> Trashloot = new List<ItemTemplate>();

        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Trashloot = GameServer.Database.SelectObjects<ItemTemplate>(DB.Column("PackageID").IsEqualTo("trashloot")).ToList();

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

                Console.WriteLine($"there are {Trashloot.Count} Trashloot items");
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

                int chance = 20;
                if (killedcon == -2) //green
                {
                    chance = 10;
                } 

                switch (killedcon)
                {
                    case -2: //green
                        chance = 10;
                        break;
                    case -1: //blue
                        chance = 15;
                        break;
                    case 0: //yellow
                        chance = 20;
                        break;
                    case 1: //orange
                        chance = 30;
                        break;
                    case 2: //red
                        chance = 50;
                        break;
                    case 3: //purp
                        chance = 75;
                        break;
                }


                if (!Util.Chance(chance)) return loot;

                int itemBonus = 0;

                switch (mob.BodyType)
                {
                    case (ushort)NpcTemplateMgr.eBodyType.Humanoid:
                        break;
                }

                ItemTemplate item = Trashloot.OrderBy(a => System.Guid.NewGuid().ToString()).FirstOrDefault();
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