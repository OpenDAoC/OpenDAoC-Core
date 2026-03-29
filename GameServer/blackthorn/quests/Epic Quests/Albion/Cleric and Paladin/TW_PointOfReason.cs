using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerClass;
using DOL.GS.Quests;
using DOL.GS.Trainer;
using log4net;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Timers;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_PoI_SpeakWithTrainer), Order = 1)]
    [QuestStep(typeof(Step_TravelAndSpeakWithSirBenitt), Order = 2)]
    [QuestStep(typeof(Step_TravelAndSpeakWithSirGwyn), Order = 3)]
    [QuestStep(typeof(Step_TravelAndSpeakWithSirAldar), Order = 4)]
    [QuestStep(typeof(Step_KillAricoer), Order = 5)]
    [QuestStep(typeof(Step_PoR_ReturnToTrainer), Order = 6)]
    public class Quest_TW_PointOfReason : BlackthornQuest
    {
        // TW - Point of Reason
        public Quest_TW_PointOfReason(DBRewardQuest dataQuest) : base(dataQuest) { }
        public Quest_TW_PointOfReason(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest) : base(questingPlayer, charQuest, baseQuest) { }

        public override string Story
        {
            get
            {
                return "Your trainer speaks of lessons learned during your absence and tasks you with a grave matter. An elusive " +
                       "assistant named Aricoer, who practices forbidden pagan magic and denounces the Church, must be found and stopped. " +
                       "A dying scout returned with crucial information: a map of Cornwall and a note mentioning a broken tower. Sir Benitt " +
                       "at Castle Sauvage knows of the scout's findings. You must journey across the realm, consulting with Sir Gwyn at " +
                       "Snowdonia Fortress and Sar Aldar at Cornwall Station to locate the heretic's tower. Once you find Aricoer in his domain, " +
                       "you must retrieve his sealed chest and return it to your trainer for the Church's reward.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Speak with your trainer about assisting in finding Aricoer. Travel to Sir Benitt at Castle Sauvage, then to Sir Gwyn " +
                       "at Snowdonia Fortress, and finally to Sar Aldar at Cornwall Station. Once you have gathered the information, journey to " +
                       "Cornwall and confront Aricoer. Defeat him, retrieve his sealed chest, and return it to your trainer in Camelot.";
            }
        }

        public override bool CanObjectStartQuest(GameObject obj)
        {
            // Camelot City
            if (obj.CurrentRegionID != 10)
                return false;

            if (obj is ClericTrainer)
                return true;

            if (obj is PaladinTrainer)
                return true;

            return false;
        }

        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            if (!base.CheckQuestQualification(giver, player)) return false;

            if (player.HasFinishedQuest(typeof(Quest_TW_DeserterAmano)) == 0)
                return false;

            return giver is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc is GameTrainer;
        }

        public override void AbortQuest()
        {
            base.AbortQuest();

            var map = m_questPlayer.Inventory.GetFirstItemByID("quest_cornwall_map", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (map != null)
            {
                m_questPlayer.Inventory.RemoveItem(map);
                m_questPlayer.Out.SendMessage("The map of Cornwall has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            var sealedChest = m_questPlayer.Inventory.GetFirstItemByID("quest_sealed_chest", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (sealedChest != null)
            {
                m_questPlayer.Inventory.RemoveItem(sealedChest);
                m_questPlayer.Out.SendMessage("The sealed chest has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }
    }

    public class Step_PoI_SpeakWithTrainer : BlackthornQuestStep
    {
        public Step_PoI_SpeakWithTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with your trainer in Camelot City about an elusive heretic named Aricoer.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            trainer.SayTo(wArgs, $"Ah, {wArgs.Name}! I have learned much while you were away, and the Church faces a new [threat]. " +
                                 $"A heretic named Aricoer practices forbidden pagan magic and spreads apostasy throughout our realm. " +
                                 $"I need your aid to stop this menace.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PointOfReason)) as Quest_TW_PointOfReason;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "threat":
                    trainer.SayTo(wArgs, $"One of our scouts returned wounded with vital information before he [died]. He brought a map " +
                                         $"of Cornwall and a note mentioning a broken tower where Aricoer dwells. Sir Benitt at Castle " +
                                         $"Sauvage can help you understand the scout's findings.");
                    break;

                case "died":
                    trainer.SayTo(wArgs, $"Journey to Castle Sauvage at the forest border. Sir Benitt will provide you with the [map] " +
                                         $"and direct you to those who can help locate the tower.");
                    break;

                case "map":
                    GiveMapItem(wArgs);
                    trainer.SayTo(wArgs, $"Go now, and may the light of faith guide your path. Seek out Sir Benitt, then Sir Gwyn at " +
                                         $"Snowdonia Fortress, and finally Sar Aldar at Cornwall Station. They will help you find Aricoer's " +
                                         $"[location].");
                    break;

                case "location":
                    trainer.SayTo(wArgs, $"Return to me once you have the sealed chest. The Church will reward your service abundantly.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        private void GiveMapItem(BTPlayer player)
        {
            var existingItem = player.Inventory.GetFirstItemByID("quest_cornwall_map", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (existingItem == null)
            {
                // Check inventory space
                if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    player.Out.SendMessage("Your inventory is full! The map of Cornwall has been dropped on the ground.",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_cornwall_map");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem map = GameInventoryItem.Create(itemTemplate);
                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(map);
                        if (groundItem != null)
                        {
                            groundItem.AddOwner(player);
                        }
                    }
                    return;
                }

                DbItemTemplate mapTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_cornwall_map");
                if (mapTemplate != null)
                {
                    GameInventoryItem map = GameInventoryItem.Create(mapTemplate);
                    if (player.ReceiveItem(null, map))
                    {
                        player.Out.SendMessage("You have received the map of Cornwall! Take it to Sir Benitt at Castle Sauvage.",
                                              eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        player.Out.SendMessage("Your inventory is full! The map of Cornwall has been dropped on the ground.",
                                              eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(map);
                        if (groundItem != null)
                        {
                            groundItem.AddOwner(player);
                        }
                    }
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public class Step_TravelAndSpeakWithSirBenitt : BlackthornQuestStep
    {
        public Step_TravelAndSpeakWithSirBenitt(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Travel to Castle Sauvage and speak with Sir Benitt about the scout's map and findings.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Sir Benitt")
                return;

            npc.SayTo(wArgs, $"Ah, I see your trainer has [sent] you. Yes, I knew that scout well. His final report speaks of a " +
                             $"heretic called Aricoer who practices forbidden magic deep in Cornwall.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Sir Benitt")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PointOfReason)) as Quest_TW_PointOfReason;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "sent":
                    npc.SayTo(wArgs, $"The scout managed to bring me a [map] of Cornwall before he succumbed to his wounds. He also " +
                                     $"mentioned a broken tower where this Aricoer dwells, but I am uncertain of its exact location.");
                    break;

                case "map":
                    npc.SayTo(wArgs, $"Take this map to Sir Gwyn at Snowdonia Fortress. He was once stationed near Cornwall and should " +
                                     $"be able to identify where this [tower] lies.");
                    break;

                case "tower":
                    npc.SayTo(wArgs, $"Go swiftly, and may your blade strike true against this heretic. Report back to your trainer when " +
                                     $"your task is complete.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Sir Benitt";
        }
    }

    public class Step_TravelAndSpeakWithSirGwyn : BlackthornQuestStep
    {
        public Step_TravelAndSpeakWithSirGwyn(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Travel to Snowdonia Fortress and show Sir Gwyn the map.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Sir Gwyn")
                return;

            npc.SayTo(wArgs, $"Welcome, traveler. I see you carry a [map]. Perhaps you seek my expertise?");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Sir Gwyn")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PointOfReason)) as Quest_TW_PointOfReason;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "map":
                    npc.SayTo(wArgs, $"Ah yes, I recognize this region well. I was once stationed near Cornwall, and I can see from your " +
                                     $"map that the [broken tower] lies in Cornwall itself, past the Cornwall station and just off the road.");
                    break;

                case "broken tower":
                    npc.SayTo(wArgs, $"This is a dangerous [task] you undertake. However, before you depart, seek out Sar Aldar at Cornwall " +
                                     $"Station. He may have additional information that will aid you.");
                    break;

                case "task":
                    npc.SayTo(wArgs, $"Go now, and may fortune favor the bold. Return to your trainer once this matter is resolved.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Sir Gwyn";
        }
    }

    public class Step_TravelAndSpeakWithSirAldar : BlackthornQuestStep
    {
        public Step_TravelAndSpeakWithSirAldar(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Travel to Cornwall Station and speak with Sar Aldar for additional information about Aricoer.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Sar Aldar")
                return;

            npc.SayTo(wArgs, $"Greetings, {wArgs.Name}. I sense you come on a [matter] of importance. Is it regarding the heretic " +
                             $"Aricoer?");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Sar Aldar")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PointOfReason)) as Quest_TW_PointOfReason;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "matter":
                    npc.SayTo(wArgs, $"Aricoer is a [dangerous] foe. He practices dark pagan magic and has drawn undead servants to his " +
                                     $"cause. The tower where he dwells will be well-guarded.");
                    break;

                case "dangerous":
                    npc.SayTo(wArgs, $"When you face him, be warned that undead creatures surround him and will aid him in [battle]. " +
                                     $"His sealed chest, when defeated, must be brought back to your trainer. Do not attempt to open it, " +
                                     $"for it is sealed with his evil magic.");
                    break;

                case "battle":
                    npc.SayTo(wArgs, $"Go forth with courage, and may the Church's blessing protect you from his corrupted arts.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Sar Aldar";
        }
    }

    public class Step_KillAricoer : BlackthornQuestStep
    {
        public Step_KillAricoer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Travel to the broken tower in Cornwall and defeat Aricoer.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            if (args.Target.Name.ToLower().Contains("aricoer"))
            {
                Current++;
                player.Out.SendMessage("Aricoer falls, his heresy finally ended!",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("A sealed chest drops from his body. Do not attempt to open it; its evil magic is beyond your comprehension.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("You must return this sealed chest to your trainer in Camelot.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                GiveSealedChestItem(player);
            }

            base.OnKillMob(args);
        }

        private void GiveSealedChestItem(BTPlayer player)
        {
            var existingItem = player.Inventory.GetFirstItemByID("quest_aricoer_sealed_chest", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (existingItem == null)
            {
                // Check inventory space
                if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    player.Out.SendMessage("Your inventory is full! The sealed chest has been dropped on the ground.",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_aricoer_sealed_chest");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem chest = GameInventoryItem.Create(itemTemplate);
                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(chest);
                        if (groundItem != null)
                        {
                            groundItem.AddOwner(player);
                        }
                    }
                    return;
                }

                DbItemTemplate chestTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_aricoer_sealed_chest");
                if (chestTemplate != null)
                {
                    GameInventoryItem chest = GameInventoryItem.Create(chestTemplate);
                    if (player.ReceiveItem(null, chest))
                    {
                        player.Out.SendMessage("You have received the sealed chest! Return it to your trainer in Camelot.",
                                              eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        this.Quest.AdvanceQuestStep();
                    }
                    else
                    {
                        player.Out.SendMessage("Your inventory is full! The sealed chest has been dropped on the ground.",
                                              eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(chest);
                        if (groundItem != null)
                        {
                            groundItem.AddOwner(player);
                        }
                    }
                }
            }
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_aricoer_sealed_chest")
            {
                Player.Out.SendMessage("You have received the sealed chest as proof of Aricoer's defeat! Return it to your trainer in Camelot.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_aricoer_sealed_chest")
            {
                Player.Out.SendMessage("You have collected the sealed chest! Return it to your trainer in Camelot.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return (target.Name.ToLower().Contains("aricoer"))
                   && target is GameNPC;
        }
    }

    public class Step_PoR_ReturnToTrainer : BlackthornQuestStep
    {
        public Step_PoR_ReturnToTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to your trainer in Camelot with the sealed chest to complete the quest.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer)
                return;

            trainer.SayTo(wArgs, $"You have returned! Tell me, have you [succeeded] in your task against Aricoer?");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PointOfReason)) as Quest_TW_PointOfReason;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "succeeded":
                    
                    trainer.SayTo(wArgs, $"Excellent! You have brought the [chest] back safely. The Church will be most pleased with " +
                                         $"your efforts in eliminating this heretic and his corrupted influence.");
                    break;

                case "chest":
                    var sealedChest = wArgs.Inventory.GetFirstItemByID("quest_aricoer_sealed_chest", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (sealedChest != null)
                    {
                        wArgs.Inventory.RemoveItem(sealedChest);
                    }
                    var map = wArgs.Inventory.GetFirstItemByID("quest_cornwall_map", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (map != null)
                    {
                        wArgs.Inventory.RemoveItem(map);
                    }
                    trainer.SayTo(wArgs, $"This sealed vessel shall be studied by the Church's scholars. Your reward is well-earned, " +
                                         $"brave warrior. The Church shall remember your faithful service against the forces of darkness.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }
}
