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
using System.Linq;
using DOL.GS.Quests;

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
                var qq = this.DataQuestList.FirstOrDefault();
                if (qq == null)
                {
                    player.Out.SendMessage($"This chest has no loot!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return true;
                }
                var playerCompletedQuestIds = player.GetFinishedQuests().Where(A => A is DQRewardQ).Select(a => (a as DQRewardQ).ID).ToList();
                bool completedQuests = this.DataQuestList.All(A => playerCompletedQuestIds.Contains(A.ID));

                /*
                 * foreach (AbstractQuest q in this.GetFinishedQuests())
            {
                if (q is DQRewardQ && (q as DQRewardQ).ID == quest.ID)
                 * */
                Console.WriteLine($"Has {this.DataQuestList.Count} Quests");
                if (completedQuests)
                {
                    player.Out.SendMessage($"You have already opened this chest!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return true;
                }
                foreach (var quest in DataQuestList)
                {
                    Console.WriteLine($"Completed {quest.Name} ? {player.HasFinishedQuest(quest)}");
                }
                return true;
                if (player.LootObjectTimer != null)
                {
                    player.LootObjectTimer.Stop();
                    player.LootObjectTimer = null;
                    player.Out.SendCloseTimerWindow();
                }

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
            //mob.DropLoot(player);

            var lootTemplates = LootMgr.GetLoot(mob, player).ToList().Where(a => a.Name != "bag of coins").ToList();
            player.Debug($"LootListID: {this.LootTableName} with {lootTemplates.ToList().Count} templates");
           
            foreach (DbItemTemplate lootTemplate in lootTemplates)
            {
                if (lootTemplate == null) continue;

                var invitem = GameInventoryItem.Create(lootTemplate);
                player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
                player.Out.SendMessage($"You loot a {invitem.Name} from the {this.Name}.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    
            }
            if (lootTemplates.ToList().Count == 0)
            {
                player.Out.SendMessage($"The {this.Name} was empty.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);

            }

            this.RemoveFromWorld();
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
