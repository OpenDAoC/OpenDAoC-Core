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
using OpenTelemetry.Trace;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Timers;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_SpeakWithMasterFerowlSOTB), Order = 1)]
    [QuestStep(typeof(Step_FindSaelonna), Order = 2)]
    [QuestStep(typeof(Step_ReturnBookToFerowl), Order = 3)]
    [QuestStep(typeof(Step_FindTreefall), Order = 4)]
    [QuestStep(typeof(Step_DeliverBarkToCaelin), Order = 5)]
    [QuestStep(typeof(Step_InformTrainerOfDemons), Order = 6)]
    public class Quest_TW_SymbolOfTheBroken : BlackthornQuest
    {
        // TW - Symbol of the Broken
        public Quest_TW_SymbolOfTheBroken(DBRewardQuest dataQuest) : base(dataQuest) { }
        public Quest_TW_SymbolOfTheBroken(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest) 
            : base(questingPlayer, charQuest, baseQuest) { }

        public override string Story
        {
            get
            {
                return "Master Ferowl, too weak to travel himself, fears Morgana's evil ways threaten the realm. " +
                       "He speaks of an Arawnite shaman named Saelonna who has seen visions of the future and may have " +
                       "inscribed them in her Book of Arawn. You must journey to Snowdonia to retrieve this book, then " +
                       "hunt down an undead beast called Treefall in the Pennine Mountains. The beast's remains may " +
                       "reveal the location of an ancient necromantic altar that Morgana seeks to use for summoning demons. " +
                       "Time is short, and the fate of the realm may rest upon your success.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Master Ferowl needs your help to stop Morgana's evil plans. Retrieve the Book of Arawn from " +
                       "Saelonna in Snowdonia, then hunt Treefall in the Pennine Mountains. Deliver the remains to " +
                       "Caelin Finan at Castle Sauvage, and finally inform your trainer in Camelot of the demonic threat.";
            }
        }

        public override bool CanObjectStartQuest(GameObject obj)
        {
            // Camelot City
            if (obj.CurrentRegionID != 10)
                return false;

            if (obj is MinstrelTrainer)
                return true;

            if (obj is WizardTrainer)
                return true;

            if (obj is SorcererTrainer)
                return true;

            return false;
        }

        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            if (!base.CheckQuestQualification(giver, player)) return false;

            /*
            // Check if player has completed Arc of Ages (Epic 7)
            bool hasCompletedArcOfAges = false;
            foreach (AbstractQuest q in player.GetFinishedQuests())
            {
                if (q.Name == "Arc of Ages (Epic 7)" || (q is DQRewardQ dq && dq.ID == 8009))
                {
                    hasCompletedArcOfAges = true;
                    break;
                }
            }

            if (!hasCompletedArcOfAges)
                return false;
            */
            return giver is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }

        public override void AbortQuest()
        {
            base.AbortQuest();
            
            var book = m_questPlayer.Inventory.GetFirstItemByID("quest_book_of_arawn", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (book != null)
            {
                m_questPlayer.Inventory.RemoveItem(book);
                m_questPlayer.Out.SendMessage("The Book of Arawn has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            var bark = m_questPlayer.Inventory.GetFirstItemByID("quest_grimwood_bark", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (bark != null)
            {
                m_questPlayer.Inventory.RemoveItem(bark);
                m_questPlayer.Out.SendMessage("The Grimwood Bark has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }
    }

    #region Quest Steps

    public class Step_SpeakWithMasterFerowlSOTB : BlackthornQuestStep
    {
        public Step_SpeakWithMasterFerowlSOTB(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with Master Ferowl upstairs in the tavern in Cotswold.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Ferowl")
            {
                npc.SayTo(wArgs, $"I have requested The Academy send someone who would be able to help. I am far too weak to travel " +
                                 $"and fear my powers would fail in battle. You don't need to assist this old man, but if you will " +
                                 $"[take up the cause] to defend this realm from Morgana's evil ways then your help would be welcome.");
            }
            if (npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)wArgs.CharacterClass.ID)
            {
                npc.SayTo(wArgs, $"Find Master Ferowl upstairs in the tavern in Cotswold. He will tell you what you need to know.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBroken)) as Quest_TW_SymbolOfTheBroken;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc.Name == "Master Ferowl")
            {
                switch (args.Text)
                {
                    case "take up the cause":
                        npc.SayTo(wArgs, $"Your choice is a wise one! I will not waste anymore time with banter. There is a rumor of an " +
                                         $"Arawnite shaman by the name of Saelonna who has seen into the future. The rumors say the shaman " +
                                         $"has been driven insane by her visions. It is my hope that Saelonna has seen Morgana's evil and " +
                                         $"perhaps inscribed it in her [Book of Arawn].");
                        break;

                    case "Book of Arawn":
                        npc.SayTo(wArgs, $"Seek out this Saelonna within the borders of Snowdonia and retrieve this book at whatever the cost. " +
                                         $"Return to me when you have completed this task. May your travel be swift and uneventful!");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Ferowl" && target is GameNPC;
        }
    }

    public class Step_FindSaelonna : BlackthornQuestStep
    {
        public Step_FindSaelonna(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Seek out the Arawnite shaman known as Saelonna in Snowdonia and kill her.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Ferowl")
            {
                npc.SayTo(wArgs, $"Seek out this Shaman Saelonna within the borders of Snowdonia and retrieve this book at whatever the cost. " +
                                 $"Return to me when you have completed this task. May your travel be swift and uneventful!");
            }

            base.OnInteractWithNPC(args);
        }
        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (args.Target.Name.ToLower().Contains("shaman saelonna"))
            {
                var player = this.Player;
                if (player != null)
                {
                    var existingItem = player.Inventory.GetFirstItemByID("quest_book_of_arawn", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (existingItem == null)
                    {
                        if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                        {
                            player.Out.SendMessage("Your inventory is full! Clear space to receive the Book of Arawn.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_book_of_arawn");
                        if (itemTemplate != null)
                        {
                            GameInventoryItem item = GameInventoryItem.Create(itemTemplate);

                            if (player.ReceiveItem(args.Target, item))
                            {
                                player.Out.SendMessage("You receive a Book of Arawn from Saelonna!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                                return;
                            }
                            else
                            {
                                player.Out.SendMessage("Your inventory is full! The Book of Arawn has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                
                                WorldInventoryItem groundItem = player.CreateItemOnTheGround(item);
                                if (groundItem != null)
                                {
                                    groundItem.AddOwner(player);
                                }
                            }
                        }
                    }
                }
            }
            base.OnKillMob(args);
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_book_of_arawn")
            {
                //Player.Out.SendMessage("You have received the Book of Arawn from Saelonna!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_book_of_arawn")
            {
                //Player.Out.SendMessage("You have received the Book of Arawn from Saelonna!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name.ToLower().Contains("saelonna") && target is GameNPC;
        }
    }

    public class Step_ReturnBookToFerowl : BlackthornQuestStep
    {
        public Step_ReturnBookToFerowl(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return the Book of Arawn to Master Ferowl in Cotswold.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Ferowl")
            {
                var book = wArgs.Inventory.GetFirstItemByID("quest_book_of_arawn", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (book != null)
                {
                    npc.SayTo(wArgs, $"Oh my! The shaman writes of an undead beast that walks within the Pennine Mountains. " +
                                     $"This undead beast was not the creation of Morgana, but a beast spawned by the Grimwoods. " +
                                     $"It seems the wood used in the creation of some ancient tower was drawn from the Grimwoods themselves. " +
                                     $"Some of the necromancers, who harvested this wood, fell prey to the Grimwoods' spells and were turned " +
                                     $"into eternal slaves. Over the years it seems many of these undead slaves were destroyed. Yet, one of the " +
                                     $"original necromancers still roams through the mountains. It appears that Morgana has used her own powers " +
                                     $"to reveal all this beast knew, including its name, [Treefall]. If this Treefall has told Morgana the location " +
                                     $"of this ancient tower, then it is imperative we locate the beast as well.");
                }
                else
                {
                    npc.SayTo(wArgs, $"You must bring me the Book of Arawn from Saelonna before we can proceed.");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBroken)) as Quest_TW_SymbolOfTheBroken;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc.Name == "Master Ferowl")
            {
                switch (args.Text)
                {
                    case "Treefall":
                        var book = wArgs.Inventory.GetFirstItemByID("quest_book_of_arawn", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (book != null)
                        {
                            wArgs.Inventory.RemoveItem(book);
                            wArgs.Out.SendMessage("Master Ferowl takes the Book of Arawn and studies it intently.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                            npc.SayTo(wArgs, $"There have been sightings of this beast in the southern portions of the Pennine Mountains. " +
                                             $"You would be wise to start your search there. Should you encounter this Treefall, slay it and " +
                                             $"return its remains to Caelin Finan of Castle Sauvage. I believe with the right combination of " +
                                             $"spells he may be able to delve the location of this tower. Now be on your way! Time is short!");
                            this.Quest.AdvanceQuestStep();
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"You must bring me the Book of Arawn first.");
                        }
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Ferowl" && target is GameNPC;
        }
    }

    public class Step_FindTreefall : BlackthornQuestStep
    {
        public Step_FindTreefall(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Find Treefall in the southern Pennine Mountains and retrieve his remains.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Ferowl")
            {
                npc.SayTo(wArgs, $"There have been sightings of this beast in the southern portions of the Pennine Mountains. " +
                                 $"You would be wise to start your search there. Should you encounter this Treefall, slay it and " +
                                 $"return its remains to Caelin Finan of Castle Sauvage. I believe with the right combination of " +
                                 $"spells he may be able to delve the location of this tower. Now be on your way! Time is short!");

            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (args.Target.Name.ToLower().Contains("treefall"))
            {
                var player = this.Player;
                if (player != null)
                {
                    var existingItem = player.Inventory.GetFirstItemByID("quest_grimwood_bark", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (existingItem == null)
                    {
                        if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                        {
                            player.Out.SendMessage("Your inventory is full! Clear space to receive the Grimwood Bark.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_grimwood_bark");
                        if (itemTemplate != null)
                        {
                            GameInventoryItem item = GameInventoryItem.Create(itemTemplate);

                            if (player.ReceiveItem(args.Target, item))
                            {
                                player.Out.SendMessage("You retrieve the dead Grimwood bark from Treefall!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                                return;
                            }
                            else
                            {
                                player.Out.SendMessage("Your inventory is full! The Grimwood Bark has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                
                                WorldInventoryItem groundItem = player.CreateItemOnTheGround(item);
                                if (groundItem != null)
                                {
                                    groundItem.AddOwner(player);
                                }
                            }
                        }
                    }
                }
            }
            base.OnKillMob(args);
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_grimwood_bark")
            {
                //Player.Out.SendMessage("You have retrieved the Grimwood Bark from Treefall!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_grimwood_bark")
            {
                //Player.Out.SendMessage("You have retrieved the Grimwood Bark from Treefall!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name.ToLower().Contains("treefall") && target is GameNPC;
        }
    }

    public class Step_DeliverBarkToCaelin : BlackthornQuestStep
    {
        public Step_DeliverBarkToCaelin(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Deliver the dead Grimwood bark to Caelin Finan at Castle Sauvage.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Caelin Finan")
            {
                var bark = wArgs.Inventory.GetFirstItemByID("quest_grimwood_bark", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (bark != null)
                {
                    npc.SayTo(wArgs, $"Ah, you bring something unusual. What can you tell me about this bark? " +
                                     $"Where did it come from, was it [Treefall]?");
                }
                else
                {
                    npc.SayTo(wArgs, $"Greetings, traveler. How may I assist you today?");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBroken)) as Quest_TW_SymbolOfTheBroken;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc.Name == "Caelin Finan")
            {
                switch (args.Text)
                {
                    case "Treefall":
                        var bark = wArgs.Inventory.GetFirstItemByID("quest_grimwood_bark", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (bark != null)
                        {
                            npc.SayTo(wArgs, $"Interesting, I have never heard of that name. I will attempt to determine what use this wood may have. One moment please!");
                            
                            wArgs.Out.SendMessage("Caelin Finan examines the Grimwood bark.", eChatType.CT_Emote, eChatLoc.CL_SystemWindow);
                            
                            ECSGameTimer examineTimer = new ECSGameTimer(npc);
                            examineTimer.Callback = (timer) =>
                            {
                                npc.Emote(eEmote.Ponder);
                                npc.SayTo(wArgs, $"Quite interesting indeed! This wood has only been used for one purpose, to build a necromantic altar! " +
                                                 $"This is very bad. If this altar exists, it could be used to summon up demons from places best not spoken about. " +
                                                 $"I assume The Academy has sent you on this mission? It may be wise to inform them of this evil wood and the power it commands!");
                                
                                wArgs.Inventory.RemoveItem(bark);
                                wArgs.Out.SendMessage("Caelin Finan takes the Grimwood bark for further study.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                
                                currentQuest.AdvanceQuestStep();
                                return 0;
                            };
                            examineTimer.Start(3000);
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"You speak of Treefall, but you don't appear to have any bark from this creature.");
                        }
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Caelin Finan" && target is GameNPC;
        }
    }

    public class Step_InformTrainerOfDemons : BlackthornQuestStep
    {
        public Step_InformTrainerOfDemons(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to your trainer in Camelot and inform them of Morgana's interests in 'raising up demons'.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer)
                return;

            if (trainer.TrainedClass != (eCharacterClass)Player.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBroken)) as Quest_TW_SymbolOfTheBroken;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            trainer.SayTo(wArgs, $"Welcome back, {wArgs.Name}. What news do you bring from your journey?");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer)
                return;

            if (trainer.TrainedClass != (eCharacterClass)Player.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBroken)) as Quest_TW_SymbolOfTheBroken;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "raising up demons":
                    trainer.SayTo(wArgs, $"Oh my! This is indeed troubling. I will ask Master Ferowl to consult with us immediately. " +
                                         $"We must determine if this is truly Morgana's goal. If her chosen path is to summon these demons " +
                                         $"then we must act at once. Locating and destroying this altar before she has a chance to use it is " +
                                         $"our only hope. Take this ring as a reward for your trouble. Return to me later and I will inform " +
                                         $"you of our decision.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override void OnSay(SayEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer)
                return;

            if (trainer.TrainedClass != (eCharacterClass)Player.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBroken)) as Quest_TW_SymbolOfTheBroken;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "raising up demons":
                    trainer.SayTo(wArgs, $"Oh my! This is indeed troubling. I will ask Master Ferowl to consult with us immediately. " +
                                         $"We must determine if this is truly Morgana's goal. If her chosen path is to summon these demons " +
                                         $"then we must act at once. Locating and destroying this altar before she has a chance to use it is " +
                                         $"our only hope. Take this ring as a reward for your trouble. Return to me later and I will inform " +
                                         $"you of our decision.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }

            base.OnSay(args);
        }
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    #endregion
}
