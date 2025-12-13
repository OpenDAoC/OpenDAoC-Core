using System;
using System.Collections.Generic;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;
using System.Reflection; 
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

        public DbItemTemplate keyItem = null;
        public LootChestController controller = null;
        public void UpdateStuff()
        {
            controller = this.GetNPCsInRadius(500).Where(a => a is LootChestController).FirstOrDefault() as LootChestController;
            if (controller == null)
            {
                controller = new LootChestController()
                {
                    X = this.X,
                    Y = this.Y,
                    Z = this.Z,
                    Heading = this.Heading,
                    CurrentRegionID = this.CurrentRegionID,
                    Name = "Chest Controller",
                    Size = 1
                };
                controller.SaveIntoDatabase();
                controller.AddToWorld();
            }
            else
            {
                controller.X = this.X;
                controller.Y = this.Y;
                controller.Z = this.Z;
                controller.SaveIntoDatabase();

            }
            controller.Model = 667;
            controller.Size = 25;
            controller.chest = this;

            //Bogmen Treasure Chest
            string keyIdnb = $"treasure_{this.InternalID}_key";
            string keyName = this.Name.Replace(" Treasure Chest", "") + "'s Key";
            controller.Say($"keyName: {keyName}");
            keyItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(keyIdnb);
            if (keyItem == null)
            {
                keyItem = new DbItemTemplate()
                {
                    Id_nb = keyIdnb,
                    Model = 583,
                    Name = keyName,
                    Description = $"Opens the {this.Name}!",
                    PackageID = "Treasure_chest_keys",
                    Price = 10

                };
                keyItem.Dirty = true;
                GameServer.Database.AddObject(keyItem);
            }
            else
            {
                if (keyItem.Name != keyName)
                {
                    keyItem.Name = keyName;
                    keyItem.Dirty = true;
                    GameServer.Database.SaveObject(keyItem);
                }
            }

        }
        public override bool AddToWorld()
        {
            UpdateStuff();
            return base.AddToWorld();
        } 
        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            Console.WriteLine($"ReceiveItem {item.Id_nb} v {keyItem.Id_nb}");
             
            Console.WriteLine($"tru");
            if (item.Id_nb == keyItem.Id_nb)
            {
                BTPlayer player = source as BTPlayer;
                player.Inventory.RemoveItem(item);
                controller.SayTo(player, $"Key");
                return true;
            } 
            return false;
        }
        public override bool Interact(GamePlayer p)
        {
            BTPlayer player = p as BTPlayer;
            if (base.Interact(player))
            {
                controller.SayTo(player, $"Hmmm, this treasure chest appears to be locked.");
                /*
                var qq = this.DataQuestList.FirstOrDefault();
                if (qq == null)
                {
                    player.Out.SendMessage($"This chest has no loot!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return true;
                }
                var playerCompletedQuestIds = player.GetFinishedQuests().Where(A => A is DQRewardQ).Select(a => (a as DQRewardQ).ID).ToList();
                bool completedQuests = this.DataQuestList.All(A => playerCompletedQuestIds.Contains(A.ID));

                
                 foreach (AbstractQuest q in this.GetFinishedQuests())
            {
                if (q is DQRewardQ && (q as DQRewardQ).ID == quest.ID)
                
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
                */
                return true;
            }
            return false;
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

    public class LootChestController : GameNPC
    {
        public LootChest chest = null;
        public override bool Interact(GamePlayer player)
        {
            SayTo(player, "Do you want to [update] the stuff?");
            return base.Interact(player);
        }
        public override eQuestIndicator GetQuestIndicator(GamePlayer player)
        {
            BTPlayer btplayer = player as BTPlayer;
            if (chest == null)
            {
                return eQuestIndicator.None;
            }
            if (!btplayer.ExploreList.Contains(chest.InternalID))
            {
                return eQuestIndicator.Pending;
            }
            return eQuestIndicator.None;
        }
        public override bool WhisperReceive(GameLiving source, string text)
        {
            switch (text)
            {
                case "update":
                    foreach (var obj in this.GetItemsInRadius(1000))
                    {
                        if (obj is LootChest lc)
                        {
                            lc.UpdateStuff();
                        }
                    }
                    break;
            }
            return base.WhisperReceive(source, text);
        }

        public override bool IsVisibleToPlayers => base.IsVisibleToPlayers;
    }
}
