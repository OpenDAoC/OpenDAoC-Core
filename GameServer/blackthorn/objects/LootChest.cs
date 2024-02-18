using System;
using System.Collections.Generic;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;
using System.Reflection;
using JNogueira.Discord.Webhook.Client;
using log4net;
using DOL.GS.Keeps;
using DOL.Database;
using ECS.Debug;

namespace DOL.GS
{
    public class LootChest : GameStaticItem
    {


        public LootChest()
            : base()
        {
        }

        public override bool Interact(GamePlayer p)
        {
            BTPlayer player = p as BTPlayer;
            if (base.Interact(player))
            {

                player.Out.SendTimerWindow("Looting: " + this.Name, 3);
                player.LootObjectTimer = new ECSGameTimer(player);
                player.LootObjectTimer.Callback = new ECSGameTimer.ECSTimerCallback(LootChestEnd);
                player.LootObjectTimer.Properties.SetProperty("player", player);
                player.LootObjectTimer.Properties.SetProperty("target", this);
                player.LootObjectTimer.Start(3 * 1000);

                return true;
            }
            return false;
        }
        private int LootChestEnd(ECSGameTimer timer)
        {
            BTPlayer player = (BTPlayer)timer.Properties.GetProperty<object>("player", null);
            LootChest obj = (LootChest)timer.Properties.GetProperty<object>("target", null);

            if (player == null || obj == null)
            {
                Console.WriteLine($"NOTHING HERE :P");
                return 0;
            }

            player.LootObjectTimer?.Stop();
            player.LootObjectTimer = null;
            player.Out.SendCloseTimerWindow();

            GameNPC mob = new GameNPC();
            mob.X = this.X;
            mob.Y = this.Y;
            mob.Z = this.Z;
            mob.CurrentRegion = this.CurrentRegion;
            mob.CurrentRegionID = this.CurrentRegionID;
            mob.XPGainers.Add(player, 100);
           
            mob.LootListID = this.LootTableName;
            Console.WriteLine($"Generatnig loot for {mob.Name}");
            mob.DropLoot(player);

            var lootTemplates = LootMgr.GetLoot(mob, player);
            foreach (DbItemTemplate lootTemplate in lootTemplates)
            {
                if (lootTemplate == null) continue;

                var invitem = GameInventoryItem.Create(lootTemplate);
                player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
                player.Out.SendMessage($"You loot a {invitem.Name} from the {this.Name}.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);

            }

                //  mob = null;

                return 0;
        }

        public override ushort Model
        {
            get
            {
                return 1596;
            }
            set
            {
                base.Model = value;
            }
        }



    }
}
