using Discord;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerClass;
using DOL.GS.Quests;
using DOL.GS.Trainer;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_SpeakWithClassTrainerAboutSymbolII), Order = 1)]
    [QuestStep(typeof(Step_KillCirfansInCornwall), Order = 2)]
    [QuestStep(typeof(Step_ReturnHeartToClassTrainer), Order = 3)]
    [QuestStep(typeof(Step_KillKingsWightInBarrows), Order = 4)]
    [QuestStep(typeof(Step_ReturnSkullToClassTrainer), Order = 5)]
    [QuestStep(typeof(Step_BringDaggerToLidmannHalsey), Order = 6)]
    [QuestStep(typeof(Step_SpeakWithEsmondAtCornwallStation), Order = 7)]
    [QuestStep(typeof(Step_ReturnToEsmondAtLevel50), Order = 8)]
    public class Quest_TW_SymbolOfTheBrokenIII : BlackthornQuest
    {
        //Traveler's Way -- Symbol of the Broken III
        public Quest_TW_SymbolOfTheBrokenIII(DBRewardQuest dataQuest)
            : base(dataQuest)
        {

        }
        public Quest_TW_SymbolOfTheBrokenIII(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {

        }

        public override string Story
        {
            get
            {
                return "Your class trainer at the Camelot Academy has uncovered a dire threat to Albion's borders. " +
                       "A powerful drake named Cirfans terrorizes the borderlands between Cornwall and Lyonesse, " +
                       "preying on travelers and merchants. You must hunt this beast and bring its heart to your trainer. " +
                       "But this is only the beginning—deep within Stonehenge Barrows, the King's Wight has awakened, " +
                       "and its cursed skull holds the key to a greater mystery. Your journey will take you to the tower " +
                       "guarding Adribard's Retreat, and ultimately to Esmond at the Cornwall Station, who holds knowledge " +
                       "that can only be shared with those who have proven themselves worthy by reaching the 50th season of their training.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Speak with your class trainer, then hunt the drake Cirfans in Cornwall. Bring the drake's heart back, " +
                       "then venture into Stonehenge Barrows to slay the King's Wight. Return the skull to your trainer, " +
                       "take the jeweled ritual dagger to Lidmann Halsay at the tower near Adribard's Retreat, and speak with " +
                       "Esmond at the Cornwall Station. Return to Esmond when you reach level 50.";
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

            // Must have completed Symbol of the Broken II
            bool hasCompletedSymbolOTBII = false;
            foreach (AbstractQuest q in player.GetFinishedQuests())
            {
                if (q.Name == "Symbol of the Broken II (Epic 9)" || (q is DQRewardQ dq && dq.ID == 8011))
                {
                    hasCompletedSymbolOTBII = true;
                    return giver is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
                }
            }

            if (!hasCompletedSymbolOTBII)
                return false;

            return true;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc.Name == "Veteran Guardsman Esmond" && npc is GameNPC;
        }

        public override void AbortQuest()
        {
            base.AbortQuest();
            
            // Remove quest items if quest is aborted
            var heart = m_questPlayer.Inventory.GetFirstItemByID("quest_cirfans_heart", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (heart != null)
            {
                m_questPlayer.Inventory.RemoveItem(heart);
                m_questPlayer.Out.SendMessage($"Cirfans Heart has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            var skull = m_questPlayer.Inventory.GetFirstItemByID("quest_kings_wight_skull", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (skull != null)
            {
                m_questPlayer.Inventory.RemoveItem(skull);
                m_questPlayer.Out.SendMessage($"The Cursed Skull has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            var dagger = m_questPlayer.Inventory.GetFirstItemByID("quest_jeweled_ritual_dagger", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (dagger != null)
            {
                m_questPlayer.Inventory.RemoveItem(dagger);
                m_questPlayer.Out.SendMessage($"The Jeweled Ritual Dagger has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }
    }

    public class Step_SpeakWithClassTrainerAboutSymbolII : BlackthornQuestStep
    {
        public Step_SpeakWithClassTrainerAboutSymbolII(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Speak to your class trainer at the Academy in Camelot.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)wArgs.CharacterClass.ID)
            {
                npc.SayTo(wArgs, $"Greetings, {wArgs.Name}. I have urgent matters to discuss regarding a [dangerous threat] " +
                    $"at our borders.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)wArgs.CharacterClass.ID)
            {
                switch (args.Text)
                {
                    case "dangerous threat":
                        npc.SayTo(wArgs, $"A powerful drake known as [Cirfans] has been terrorizing the borderlands between " +
                            $"Cornwall and Lyonesse. Many travelers have fallen to this beast's fury.");
                        break;
                    case "Cirfans":
                        npc.SayTo(wArgs, $"Cirfans is a named drake of immense power. He can be found along the southern side " +
                            $"of the road on the border of Lyonesse and Cornwall. You must [hunt] him down and bring me his heart.");
                        break;
                    case "hunt":
                        npc.SayTo(wArgs, $"Slay Cirfans and extract his heart. This will be no easy task, drakes are formidable foes. " +
                            $"Return to me when you have [succeeded], and I shall reveal the next phase of your quest.");
                        break;
                    case "succeeded":
                        npc.SayTo(wArgs, $"May the light of Albion guide you, {wArgs.Name}. Be wary, for Cirfans is cunning and deadly. " +
                            $"Return to me with the drake's heart, and your journey shall continue.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public class Step_KillCirfansInCornwall : BlackthornQuestStep
    {
        public Step_KillCirfansInCornwall(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Travel to the Cornwall/Lyonesse border and slay Cirfans, the named drake.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (args.Target.Name.ToLower().Contains("cirfans"))
            {
                var existingItem = player.Inventory.GetFirstItemByID("quest_cirfans_heart", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (existingItem == null)
                {
                    // Check inventory space first
                    if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                    {
                        player.Out.SendMessage("Your inventory is full! Clear space to receive Cirfans' Heart.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_cirfans_heart");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem heart = GameInventoryItem.Create(itemTemplate);

                        if (player.ReceiveItem(args.Target, heart))
                        {
                            // Quest will advance with OnGiveItemToPlayer event
                            return;
                        }
                        else
                        {
                            player.Out.SendMessage("Your inventory is full! Cirfans Heart has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                            WorldInventoryItem groundItem = player.CreateItemOnTheGround(heart);
                            if (groundItem != null)
                            {
                                groundItem.AddOwner(player);
                            }
                        }
                    }
                }
            }
            base.OnKillMob(args);
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_cirfans_heart")
            {
                Player.Out.SendMessage("You have extracted the heart from Cirfans' corpse!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                Player.Out.SendMessage("Return to your class trainer at the Academy with this trophy.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_cirfans_heart")
            {
                Player.Out.SendMessage("You have extracted the heart from Cirfans' corpse!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                Player.Out.SendMessage("Return to your class trainer at the Academy with this trophy.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name.ToLower().Contains("cirfans") && target is GameNPC;
        }
    }

    public class Step_ReturnHeartToClassTrainer : BlackthornQuestStep
    {
        public Step_ReturnHeartToClassTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Return Cirfans' heart to your class trainer at the Academy.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)wArgs.CharacterClass.ID)
            {
                var heart = wArgs.Inventory.GetFirstItemByID("quest_cirfans_heart", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (heart != null)
                {
                    npc.SayTo(wArgs, $"You have returned! The drake's heart, let me [examine] this prize.");
                }
                else
                {
                    npc.SayTo(wArgs, $"You return empty-handed. Seek out Cirfans and bring me his heart before we can proceed.");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBrokenIII)) as Quest_TW_SymbolOfTheBrokenIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)wArgs.CharacterClass.ID)
            {
                switch (args.Text)
                {
                    case "examine":
                        var heart = wArgs.Inventory.GetFirstItemByID("quest_cirfans_heart", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (heart != null)
                        {
                            npc.SayTo(wArgs, $"Excellent work, {wArgs.Name}! The drake's power still pulses within this heart. " +
                                $"But my investigation has uncovered something even more [sinister].");
                        }
                        break;
                    case "sinister":
                        npc.SayTo(wArgs, $"Deep within Stonehenge Barrows, an ancient evil has stirred. The [King's Wight] " +
                            $"has awakened from its slumber, and its cursed presence threatens all who dare enter those halls.");
                        break;
                    case "King's Wight":
                        npc.SayTo(wArgs, $"The King's Wight guards the deepest chambers of the Barrows. You must venture into " +
                            $"those dark depths and destroy this creature. Bring me its [skull] as proof of your victory.");
                        break;
                    case "skull":
                        var heartToRemove = wArgs.Inventory.GetFirstItemByID("quest_cirfans_heart", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (heartToRemove != null)
                        {
                            wArgs.Inventory.RemoveItem(heartToRemove);
                            wArgs.Out.SendMessage("Your trainer takes the drake's heart for study.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            
                            npc.SayTo(wArgs, $"This will be a perilous task. The King's Wight is not to be underestimated, very few " +
                                $"can face such a foe alone. Gather allies if you must, but return with the cursed skull. " +
                                $"I shall [await] your return.");
                        }
                        break;
                    case "await":
                        npc.SayTo(wArgs, $"Go now, {wArgs.Name}. Stonehenge Barrows await, and the King's Wight must be vanquished. " +
                            $"May fortune favor you in this dangerous endeavor.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (args.Target.Name.ToLower().Contains("cirfans"))
            {
                var existingItem = player.Inventory.GetFirstItemByID("quest_cirfans_heart", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (existingItem == null)
                {
                    // Check inventory space first
                    if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                    {
                        player.Out.SendMessage("Your inventory is full! Clear space to receive Cirfans' Heart.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_cirfans_heart");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem heart = GameInventoryItem.Create(itemTemplate);

                        if (player.ReceiveItem(args.Target, heart))
                        {
                            // Quest will advance with OnGiveItemToPlayer event
                            return;
                        }
                        else
                        {
                            player.Out.SendMessage("Your inventory is full! Cirfans Heart has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                            WorldInventoryItem groundItem = player.CreateItemOnTheGround(heart);
                            if (groundItem != null)
                            {
                                groundItem.AddOwner(player);
                            }
                        }
                    }
                }
            }
            base.OnKillMob(args);
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_cirfans_heart")
            {
                Player.Out.SendMessage("You have extracted the heart from Cirfans' corpse!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                Player.Out.SendMessage("Return to your class trainer at the Academy with this trophy.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_cirfans_heart")
            {
                Player.Out.SendMessage("You have extracted the heart from Cirfans' corpse!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                Player.Out.SendMessage("Return to your class trainer at the Academy with this trophy.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public class Step_KillKingsWightInBarrows : BlackthornQuestStep
    {
        public Step_KillKingsWightInBarrows(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Venture to the bottom of Stonehenge Barrows and slay the King's Wight.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (args.Target.Name.ToLower().Contains("king's wight") || args.Target.Name.ToLower().Contains("kings wight"))
            {
                var existingItem = player.Inventory.GetFirstItemByID("quest_kings_wight_skull", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (existingItem == null)
                {
                    // Check inventory space first
                    if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                    {
                        player.Out.SendMessage("Your inventory is full! Clear space to receive the King's Wight Skull.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_kings_wight_skull");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem skull = GameInventoryItem.Create(itemTemplate);

                        if (player.ReceiveItem(args.Target, skull))
                        {
                            // Quest will advance with OnGiveItemToPlayer event
                            return;
                        }
                        else
                        {
                            player.Out.SendMessage("Your inventory is full! The King's Wight Skull has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                            WorldInventoryItem groundItem = player.CreateItemOnTheGround(skull);
                            if (groundItem != null)
                            {
                                groundItem.AddOwner(player);
                            }
                        }
                    }
                }
            }
            base.OnKillMob(args);
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_kings_wight_skull")
            {
                Player.Out.SendMessage("You have claimed the cursed skull from the King's Wight!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                Player.Out.SendMessage("Return to your class trainer at the Academy with this grim trophy.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_kings_wight_skull")
            {
                Player.Out.SendMessage("You have claimed the cursed skull from the King's Wight!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                Player.Out.SendMessage("Return to your class trainer at the Academy with this grim trophy.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return (target.Name.ToLower().Contains("king's wight") || target.Name.ToLower().Contains("kings wight"))
                   && target is GameNPC;
        }
    }

    public class Step_ReturnSkullToClassTrainer : BlackthornQuestStep
    {
        public Step_ReturnSkullToClassTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Return the King's Wight skull to your class trainer at the Academy.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)wArgs.CharacterClass.ID)
            {
                var skull = wArgs.Inventory.GetFirstItemByID("quest_kings_wight_skull", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (skull != null)
                {
                    npc.SayTo(wArgs, $"You have triumphed! The cursed skull, such dark energy emanates from it. " +
                        $"Let me [inspect] this artifact closely.");
                }
                else
                {
                    npc.SayTo(wArgs, $"The King's Wight still haunts the depths of Stonehenge Barrows. Return when you have " +
                        $"vanquished this foe and claimed its skull.");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBrokenIII)) as Quest_TW_SymbolOfTheBrokenIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)wArgs.CharacterClass.ID)
            {
                switch (args.Text)
                {
                    case "inspect":
                        var skull = wArgs.Inventory.GetFirstItemByID("quest_kings_wight_skull", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (skull != null)
                        {
                            npc.SayTo(wArgs, $"Remarkable... this skull contains ancient power. Combined with the drake's heart, " +
                                $"I can forge something of great importance. Take this [jeweled ritual dagger].");
                            
                            // Check inventory space first
                            if (!wArgs.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                            {
                                wArgs.Out.SendMessage("Your inventory is full! Clear space to receive the Jeweled Ritual Dagger.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                return;
                            }

                            // Remove skull
                            wArgs.Inventory.RemoveItem(skull);
                            
                            // Give dagger
                            DbItemTemplate daggerTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_jeweled_ritual_dagger");
                            if (daggerTemplate != null)
                            {
                                GameInventoryItem dagger = GameInventoryItem.Create(daggerTemplate);
                                wArgs.ReceiveItem(npc, dagger);
                            }
                        }
                        break;
                    case "jeweled ritual dagger":
                        npc.SayTo(wArgs, $"This dagger has been imbued with the essence of both the drake and the wight. " +
                            $"You must take it to [Lidmann Halsey], who guards the tower near Adribard's Retreat.");
                        break;
                    case "Lidmann Halsey":
                        npc.SayTo(wArgs, $"Lidmann Halsey is a stalwart guardian stationed at the tower. He will know what must be " +
                            $"done with this artifact. Seek him out and deliver the dagger to him. Your [journey] continues, brave one.");
                        break;
                    case "journey":
                        npc.SayTo(wArgs, $"Go now, {wArgs.Name}. Find Lidmann Halsey at the tower and present him with the " +
                            $"jeweled ritual dagger. May the light guide your path.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (args.Target.Name.ToLower().Contains("king's wight") || args.Target.Name.ToLower().Contains("kings wight"))
            {
                var existingItem = player.Inventory.GetFirstItemByID("quest_kings_wight_skull", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (existingItem == null)
                {
                    // Check inventory space first
                    if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                    {
                        player.Out.SendMessage("Your inventory is full! Clear space to receive the King's Wight Skull.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_kings_wight_skull");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem skull = GameInventoryItem.Create(itemTemplate);

                        if (player.ReceiveItem(args.Target, skull))
                        {
                            // Quest will advance with OnGiveItemToPlayer event
                            return;
                        }
                        else
                        {
                            player.Out.SendMessage("Your inventory is full! The King's Wight Skull has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                            WorldInventoryItem groundItem = player.CreateItemOnTheGround(skull);
                            if (groundItem != null)
                            {
                                groundItem.AddOwner(player);
                            }
                        }
                    }
                }
            }
            base.OnKillMob(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_kings_wight_skull")
            {
                Player.Out.SendMessage("You have claimed the cursed skull from the King's Wight!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                Player.Out.SendMessage("Return to your class trainer at the Academy with this grim trophy.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            base.OnLootItem(args);
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_jeweled_ritual_dagger")
            {
                Player.Out.SendMessage("You have received the Jeweled Ritual Dagger!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            }
            if (args.Item.Id_nb == "quest_kings_wight_skull")
            {
                Player.Out.SendMessage("You have claimed the cursed skull from the King's Wight!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                Player.Out.SendMessage("Return to your class trainer at the Academy with this grim trophy.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            base.OnGiveItemToPlayer(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public class Step_BringDaggerToLidmannHalsey : BlackthornQuestStep
    {
        public Step_BringDaggerToLidmannHalsey(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Take the jeweled ritual dagger to Lidmann Halsey at the tower near Adribard's Retreat.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Lidmann Halsey")
            {
                var dagger = wArgs.Inventory.GetFirstItemByID("quest_jeweled_ritual_dagger", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (dagger != null)
                {
                    npc.SayTo(wArgs, $"Greetings, traveler. I sense you carry something of great [importance].");
                }
                else
                {
                    npc.SayTo(wArgs, $"State your business here, adventurer. This tower is not for idle visitors.");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBrokenIII)) as Quest_TW_SymbolOfTheBrokenIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc.Name == "Lidmann Halsey")
            {
                switch (args.Text)
                {
                    case "importance":
                        var dagger = wArgs.Inventory.GetFirstItemByID("quest_jeweled_ritual_dagger", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (dagger != null)
                        {
                            npc.SayTo(wArgs, $"Ah, the jeweled ritual dagger! Your trainer has done well to forge this. " +
                                $"Let me [examine] it more closely.");
                        }
                        break;
                    case "examine":
                        var daggerToRemove = wArgs.Inventory.GetFirstItemByID("quest_jeweled_ritual_dagger", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (daggerToRemove != null)
                        {
                            wArgs.Inventory.RemoveItem(daggerToRemove);
                            wArgs.Out.SendMessage("Lidmann Halsay takes the jeweled ritual dagger from you.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            
                            npc.SayTo(wArgs, $"This artifact will serve us well in the battles to come. You have proven yourself " +
                                $"a worthy champion of Albion. But your quest is not yet [complete].");
                        }
                        break;
                    case "complete":
                        npc.SayTo(wArgs, $"There is one more task. You must seek out [Esmond] at the Cornwall Station. " +
                            $"He is a well-traveled scholar who may have vital information for you.");
                        break;
                    case "Esmond":
                        npc.SayTo(wArgs, $"Esmond has explored the borders of Lyonesse extensively and knows much about the region. " +
                            $"Speak with him, he may have clues about the tower you seek. Go now, and may fortune [favor] you.");
                        break;
                    case "favor":
                        npc.SayTo(wArgs, $"Safe travels, {wArgs.Name}. Esmond awaits you at the Cornwall Station.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Lidmann Halsey" && target is GameNPC;
        }
    }

    public class Step_SpeakWithEsmondAtCornwallStation : BlackthornQuestStep
    {
        public Step_SpeakWithEsmondAtCornwallStation(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Speak with Esmond at the Cornwall Station about the tower.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Veteran Guardsman Esmond")
            {
                npc.SayTo(wArgs, $"Ah, another adventurer seeking knowledge! You must be the one Lidmann mentioned. " +
                    $"You wish to know about the [tower], yes?");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBrokenIII)) as Quest_TW_SymbolOfTheBrokenIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc.Name == "Veteran Guardsman Esmond")
            {
                switch (args.Text)
                {
                    case "tower":
                        npc.SayTo(wArgs, $"I have traveled extensively within the borders of Lyonesse, and I know of several towers " +
                            $"and hidden places. But the information you seek... it is not something I share lightly. " +
                            $"Such knowledge requires [maturity] and experience.");
                        break;
                    case "maturity":
                        npc.SayTo(wArgs, $"The secrets I hold are dangerous in inexperienced hands. You must prove yourself further " +
                            $"by reaching the 50th [season] of your training. Only then will you be ready for what I must reveal.");
                        break;
                    case "season":
                        npc.SayTo(wArgs, $"Continue your training, {wArgs.Name}. Hone your skills, face greater challenges, and when " +
                            $"you have reached level 50, return to me. I shall be [waiting] here at the Cornwall Station.");
                        break;
                    case "waiting":
                        npc.SayTo(wArgs, $"Go forth and grow stronger. The path ahead is perilous, but I believe you have the " +
                            $"potential to overcome it. Return when you have achieved level 50.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Veteran Guardsman Esmond" && target is GameNPC;
        }
    }

    public class Step_ReturnToEsmondAtLevel50 : BlackthornQuestStep
    {
        public Step_ReturnToEsmondAtLevel50(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Return to Esmond at the Cornwall Station when you have reached level 50.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Veteran Guardsman Esmond")
            {
                if (wArgs.Level >= 50)
                {
                    npc.SayTo(wArgs, $"Welcome back, {wArgs.Name}! I can see you have grown much stronger since we last spoke. " +
                        $"You have reached the 50th season of your training. You are now [ready] for what I must tell you.");
                }
                else
                {
                    npc.SayTo(wArgs, $"You have not yet reached level 50, {wArgs.Name}. Continue your training and return when " +
                        $"you are ready. The secrets I hold require true mastery.");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBrokenIII)) as Quest_TW_SymbolOfTheBrokenIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc.Name == "Veteran Guardsman Esmond")
            {
                if (wArgs.Level < 50)
                {
                    npc.SayTo(wArgs, $"You must reach level 50 before I can share what I know. Train well, {wArgs.Name}.");
                    return;
                }

                switch (args.Text)
                {
                    case "ready":
                        npc.SayTo(wArgs, $"Indeed you are. The tower you seek holds great power and even greater danger. " +
                            $"What I am about to reveal has been kept secret for generations. Are you certain you wish to [proceed]?");
                        break;
                    case "proceed":
                        npc.SayTo(wArgs, $"Very well. The location of the tower is... actually, I believe your journey has " +
                            $"prepared you well enough. The knowledge you seek lies not in coordinates, but in your own [experience].");
                        break;
                    case "experience":
                        npc.SayTo(wArgs, $"You have faced drakes, undead kings, and cursed artifacts. You have proven your worth " +
                            $"to your trainer, to Lidmann Halsay, and to me. The true [reward] is the strength and " +
                            $"wisdom you have gained along this path.");
                        break;
                    case "reward":
                        npc.SayTo(wArgs, $"You are now ready for whatever challenges lie ahead, {wArgs.Name}. The Symbol of the Broken " +
                            $"has been reforged through your trials. May it serve you well in the battles to come. Your quest is [complete].");
                        break;
                    case "complete":
                        npc.SayTo(wArgs, $"Go forth, champion of Albion. Your deeds will be remembered, and your name shall be " +
                            $"spoken with honor. May the light guide you always.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Veteran Guardsman Esmond" && target is GameNPC;
        }
    }
}