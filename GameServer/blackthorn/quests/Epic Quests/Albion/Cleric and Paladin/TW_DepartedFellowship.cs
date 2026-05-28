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
using System.Threading;
using System.Timers;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_DF_SpeakWithTrainer), Order = 1)]
    [QuestStep(typeof(Step_DF_SpeakWithLoreMasterAlain), Order = 2)]
    [QuestStep(typeof(Step_DF_SpeakWithSirTilian), Order = 3)]
    [QuestStep(typeof(Step_DF_SpeakWithBrotherOnoloth), Order = 4)]
    [QuestStep(typeof(Step_DF_KillArchdruirCadwallen), Order = 5)]
    [QuestStep(typeof(Step_DF_ReturnDaggerToTilian), Order = 6)]
    [QuestStep(typeof(Step_DF_SlayFellwoods), Order = 7)]
    [QuestStep(typeof(Step_DF_SlaySpirit), Order = 8)]
    [QuestStep(typeof(Step_DF_ReturnToTrainerFinal), Order = 9)]
    public class Quest_TW_DepartedFellowship : BlackthornQuest
    {
        // TW - Departed Fellowship
        public const int QUEST_ID = 700001;
        public const string uuid = "Quest_TW_DepartedFellowship";

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public Quest_TW_DepartedFellowship(DBRewardQuest dataQuest) : base(dataQuest) { }
        public Quest_TW_DepartedFellowship(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest) : base(questingPlayer, charQuest, baseQuest) { }

        public override string Story
        {
            get
            {
                return "The Church's investigation into the evil cults that plague Albion has led to a troubling discovery: " +
                       "druids of a corrupted order have been performing dark rituals in the depths of the Campacorentin forest. " +
                       "At the heart of their conspiracy lies Archdruid Cadwallen, who wields a sacrificial dagger of immense power. " +
                       "Your trainer has tasked you with consulting the scholars of the Academy and the knights of the realm to uncover " +
                       "the location of this underground temple. Once you have located Cadwallen and claimed his dagger, you must use it " +
                       "to slay the corrupted fellwood spirits that serve the dark druid order, and finally confront the ancient spirit " +
                       "that guards the northern tower near Hadrian's Wall. Only then can the Church's victory over the cult be assured.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Speak with your trainer about an evil cult. Consult with Loremaster Alain at the Academy, Sir Tilian at Castle Sauvage, " +
                       "and Brother Onoloth at Adribard's Retreat to learn of the Keltoi Fogou in the Campacorentin forest. Slay Archdruid Cadwallen " +
                       "to obtain his sacrificial dagger. Return the dagger to Sir Tilian, then seek out and slay the five corrupted fellwoods: " +
                       "Hornbeam, Silver Oaken, Golden Oaken, Knotted, and Gnarled. Finally, journey to Hadrian's Wall and defeat the spirit " +
                       "Ceriallen guarding the ruined tower. Return triumphant to your trainer in Camelot.";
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

            if (player.HasFinishedQuest(typeof(Quest_TW_ChainsOfDeath)) == 0)
                return false;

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

            var dagger = m_questPlayer.Inventory.GetFirstItemByID("quest_cadwallen_dagger", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (dagger != null)
            {
                m_questPlayer.Inventory.RemoveItem(dagger);
                m_questPlayer.Out.SendMessage("Cadwallen's sacrificial dagger has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            var branch1 = m_questPlayer.Inventory.GetFirstItemByID("quest_hornbeam_branch", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (branch1 != null)
            {
                m_questPlayer.Inventory.RemoveItem(branch1);
                m_questPlayer.Out.SendMessage("The glowing hornbeam branch has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            var branch2 = m_questPlayer.Inventory.GetFirstItemByID("quest_silver_oaken_branch", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (branch2 != null)
            {
                m_questPlayer.Inventory.RemoveItem(branch2);
                m_questPlayer.Out.SendMessage("The glowing silver oaken branch has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            var branch3 = m_questPlayer.Inventory.GetFirstItemByID("quest_golden_oaken_branch", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (branch3 != null)
            {
                m_questPlayer.Inventory.RemoveItem(branch3);
                m_questPlayer.Out.SendMessage("The glowing golden oaken branch has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            var branch4 = m_questPlayer.Inventory.GetFirstItemByID("quest_knotted_branch", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (branch4 != null)
            {
                m_questPlayer.Inventory.RemoveItem(branch4);
                m_questPlayer.Out.SendMessage("The glowing knotted branch has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            var branch5 = m_questPlayer.Inventory.GetFirstItemByID("quest_gnarled_branch", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (branch5 != null)
            {
                m_questPlayer.Inventory.RemoveItem(branch5);
                m_questPlayer.Out.SendMessage("The glowing gnarled branch has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }

        public static void InitializeQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(uuid));
                if (existingQuest != null)
                {
                    log.Info($"Quest_TW_DepartedFellowship already exists in database.");
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest?.UUID == uuid) == false)
                        GameObject.AddDataQuestToCache(new Quest_TW_DepartedFellowship(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = QUEST_ID,
                    Name = "Traveler's Way - Departed Fellowship",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Investigate the corrupted druids threatening Albion and slay Archdruid Cadwallen.",
                    StoryText = "The Church's investigation into the evil cults that plague Albion has led to a troubling discovery: " +
                                "druids of a corrupted order have been performing dark rituals in the depths of the Campacorentin forest.",
                    AcceptText = "Speak with your trainer in Camelot City to begin your investigation of the evil cult.",
                    MaxCount = 1,
                    MinLevel = 20,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "Quest_TW_DepartedFellowship",
                    UUID = uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_DepartedFellowship).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = QUEST_ID,
                    Description = "Speak with your trainer in Camelot City.",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_DepartedFellowship(dbQuest));

                log.Info("Quest_TW_DepartedFellowship initialized in database.");
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize Quest_TW_DepartedFellowship: {ex.Message}", ex);
            }
        }
    }

    public static class Quest_TW_DepartedFellowshipBootstrap
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Quest_TW_DepartedFellowship.InitializeQuest();

            if (log.IsInfoEnabled)
                log.Info("Quest_TW_DepartedFellowshipBootstrap initialized.");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
        }
    }

    public class Step_DF_SpeakWithTrainer : BlackthornQuestStep
    {
        public Step_DF_SpeakWithTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with your trainer in Camelot City about the evil cult threatening the realm.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            trainer.SayTo(wArgs, $"Ah, {wArgs.Name}! I have grave news. The Church has uncovered evidence of an [evil cult] that " +
                                 $"practices dark rituals in the depths of our realm. We must put an end to this threat before " +
                                 $"it spreads further.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_DepartedFellowship)) as Quest_TW_DepartedFellowship;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "evil cult":
                    trainer.SayTo(wArgs, $"These are not ordinary heretics. They are druids who have turned to [dark magic], " +
                                         $"corrupting the very forest they once stewarded. We must learn more about their practices.");
                    break;

                case "dark magic":
                    trainer.SayTo(wArgs, $"Loremaster Alain at the Academy may have information about these druids. Consult with him, " +
                                         $"and then report to Sir Tilian at Castle Sauvage. He has been investigating the cult's activities.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public class Step_DF_SpeakWithLoreMasterAlain : BlackthornQuestStep
    {
        public Step_DF_SpeakWithLoreMasterAlain(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with Loremaster Alain at the Academy in Camelot.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Loremaster Alain")
                return;

            npc.SayTo(wArgs, $"Greetings, {wArgs.Name}. I sense your trainer has sent you regarding the [druid conspiracy]. " +
                             $"Come, let me share what we have learned.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Loremaster Alain")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_DepartedFellowship)) as Quest_TW_DepartedFellowship;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "druid conspiracy":
                    npc.SayTo(wArgs, $"The druids have corrupted their ancient knowledge. At the heart of their conspiracy is one " +
                                     $"called Archdruid [Cadwallen], who wields a dagger of terrible power. This weapon is key to their rituals.");
                    break;

                case "Cadwallen":
                    npc.SayTo(wArgs, $"Sir Tilian at Castle Sauvage has been tracking the cult's movements. He may know more about " +
                                     $"where this druid hides.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Loremaster Alain";
        }
    }

    public class Step_DF_SpeakWithSirTilian : BlackthornQuestStep
    {
        public Step_DF_SpeakWithSirTilian(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with Sir Tilian at Castle Sauvage about the evil cult.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Sir Tilian")
                return;

            npc.SayTo(wArgs, $"Welcome, {wArgs.Name}. Your trainer has informed me of your coming. Yes, I have been tracking " +
                             $"the [cult] and their dark practices. The situation is dire.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Sir Tilian")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_DepartedFellowship)) as Quest_TW_DepartedFellowship;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "cult":
                    npc.SayTo(wArgs, $"These corrupted druids have established a [place of learning] deep beneath the Campacorentin forest. " +
                                     $"Their leader, Archdruid Cadwallen, commands dark magic from this underground temple.");
                    break;

                case "place of learning":
                    npc.SayTo(wArgs, $"You must seek out Brother Onoloth at Adribard's Retreat. He may know the exact location of " +
                                     $"this [druid sanctuary]. He has studied the druids for many years.");
                    break;

                case "druid sanctuary":
                    npc.SayTo(wArgs, $"Go now. Time is of the essence.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Sir Tilian";
        }
    }

    public class Step_DF_SpeakWithBrotherOnoloth : BlackthornQuestStep
    {
        public Step_DF_SpeakWithBrotherOnoloth(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with Brother Onoloth at Adribard's Retreat about the druid place of learning.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Brother Onoloth")
                return;

            npc.SayTo(wArgs, $"Greetings, {wArgs.Name}. I have been expecting you. The [druid sanctuary] you seek " +
                             $"is a place of great evil and ancient power.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Brother Onoloth")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_DepartedFellowship)) as Quest_TW_DepartedFellowship;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "druid sanctuary":
                    npc.SayTo(wArgs, $"It is called the Keltoi [Fogou], a place of ancient druid ritual. The druids believe the underground " +
                                     $"temple channels the power of the earth itself. Archdruid Cadwallen dwells within, leading his corruption.");
                    break;

                case "Fogou":
                    npc.SayTo(wArgs, $"It lies deep beneath the Campacorentin forest. You must descend to the lowest levels and find " +
                                     $"the central hall where Cadwallen performs his dark rituals. When you obtain his sacrificial dagger, " +
                                     $"return it to Sir Tilian. It will aid you in your final tasks.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Brother Onoloth";
        }
    }

    public class Step_DF_KillArchdruirCadwallen : BlackthornQuestStep
    {
        public Step_DF_KillArchdruirCadwallen(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Locate and slay Archdruid Cadwallen in the Keltoi Fogou within the Campacorentin forest.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            if (args.Target.Name.ToLower().Contains("archdruid cadwallen"))
            {
                Current++;
                player.Out.SendMessage("Archdruid Cadwallen falls before your righteous blade!",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("A sacrificial dagger drops from his body, glowing with dark power.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                GiveSacrificalDagger(player);
            }

            base.OnKillMob(args);
        }

        private void GiveSacrificalDagger(BTPlayer player)
        {
            var existingItem = player.Inventory.GetFirstItemByID("quest_cadwallen_dagger", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (existingItem == null)
            {
                if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    player.Out.SendMessage("Your inventory is full! Cadwallen's sacrificial dagger has been dropped on the ground.",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_cadwallen_dagger");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem dagger = GameInventoryItem.Create(itemTemplate);
                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(dagger);
                        if (groundItem != null)
                        {
                            groundItem.AddOwner(player);
                        }
                    }
                    return;
                }

                DbItemTemplate daggerTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_cadwallen_dagger");
                if (daggerTemplate != null)
                {
                    GameInventoryItem dagger = GameInventoryItem.Create(daggerTemplate);
                    if (player.ReceiveItem(null, dagger))
                    {
                        player.Out.SendMessage("You have obtained Cadwallen's sacrificial dagger!",
                                              eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        this.Quest.AdvanceQuestStep();
                    }
                    else
                    {
                        player.Out.SendMessage("Your inventory is full! Cadwallen's sacrificial dagger has been dropped on the ground.",
                                              eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(dagger);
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
            if (args.Item.Id_nb == "quest_cadwallen_dagger")
            {
                Player.Out.SendMessage("You have obtained Cadwallen's sacrificial dagger! Return it to Sir Tilian.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_cadwallen_dagger")
            {
                Player.Out.SendMessage("You have collected Cadwallen's sacrificial dagger! Return it to Sir Tilian.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name.Contains("Archdruid Cadwallen");
        }
    }

    public class Step_DF_ReturnDaggerToTilian : BlackthornQuestStep
    {
        public Step_DF_ReturnDaggerToTilian(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to Sir Tilian at Castle Sauvage and show him Cadwallen's sacrificial dagger.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Sir Tilian")
                return;

            var dagger = wArgs.Inventory.GetFirstItemByID("quest_cadwallen_dagger", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (dagger != null)
            {
                npc.SayTo(wArgs, $"You have succeeded! You carry Cadwallen's [dagger]. This weapon is the key to breaking the curse " +
                                 $"that binds the corrupted fellwoods.");
            }
            else
            {
                npc.SayTo(wArgs, $"Have you obtained Cadwallen's sacrificial dagger? Without it, we cannot proceed.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Sir Tilian")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_DepartedFellowship)) as Quest_TW_DepartedFellowship;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "dagger":
                    var dagger = wArgs.Inventory.GetFirstItemByID("quest_cadwallen_dagger", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (dagger != null)
                    {
                        npc.SayTo(wArgs, $"Excellent! Now you must use this dagger to slay the [corrupted fellwoods] that serve the dark druid order. " +
                                         $"These trees have become twisted instruments of evil. Keep the dagger with you at all times, it will aid you in your task.");
                    }
                    break;

                case "corrupted fellwoods":
                    npc.SayTo(wArgs, $"There are five of them: Hornbeam, Silver Oaken, Golden Oaken, Knotted, and Gnarled. " +
                                     $"Slay each one and collect the glowing branches they drop. You will find them in Forest Sauvage and the Pennine Mountains.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Sir Tilian";
        }
    }

    public class Step_DF_SlayFellwoods : BlackthornQuestStep
    {
        public Step_DF_SlayFellwoods(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 5; // Five fellwoods to slay
        }

        public override string Description
        {
            get
            {
                return "Slay the five corrupted fellwoods: Hornbeam, Silver Oaken, Gold Oaken, Knotted, and Gnarled. " +
                       "Collect the glowing branches they drop.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            string mobName = args.Target.Name.ToLower();

            bool isFellwood = mobName.Contains("hornbeam fellwood") || mobName.Contains("silver oaken") ||
                              mobName.Contains("gold oaken") || mobName.Contains("knotted fellwood") ||
                              mobName.Contains("gnarled fellwood");

            if (!isFellwood)
            {
                base.OnKillMob(args);
                return;
            }

            var dagger = player.Inventory.GetFirstItemByID("quest_cadwallen_dagger", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (dagger == null)
            {
                player.Out.SendMessage("You need Cadwallen's sacrificial dagger in your possession to obtain the glowing branches from the fellwoods!",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                base.OnKillMob(args);
                return;
            }

            var branch1 = player.Inventory.GetFirstItemByID("quest_hornbeam_branch", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            var branch2 = player.Inventory.GetFirstItemByID("quest_silver_oaken_branch", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            var branch3 = player.Inventory.GetFirstItemByID("quest_golden_oaken_branch", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            var branch4 = player.Inventory.GetFirstItemByID("quest_knotted_branch", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            var branch5 = player.Inventory.GetFirstItemByID("quest_gnarled_branch", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

            if (mobName.Contains("hornbeam fellwood") && branch1 == null)
            {
                Current++;
                player.Out.SendMessage("A quest target has been slain!",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("The Hornbeam Fellwood falls! A glowing branch drops from its remains.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                GiveGlowingBranch(player, "quest_hornbeam_branch");
            }
            else if (mobName.Contains("silver oaken") && branch2 == null)
            {
                Current++;
                player.Out.SendMessage("A quest target has been slain!",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("The Silver Oaken Fellwood falls! A glowing branch drops from its remains.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                GiveGlowingBranch(player, "quest_silver_oaken_branch");
            }
            else if (mobName.Contains("gold oaken") && branch3 == null)
            {
                Current++;
                player.Out.SendMessage("A quest target has been slain!",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("The Golden Oaken Fellwood falls! A glowing branch drops from its remains.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                GiveGlowingBranch(player, "quest_golden_oaken_branch");
            }
            else if (mobName.Contains("knotted fellwood") && branch4 == null)
            {
                Current++;
                player.Out.SendMessage("A quest target has been slain!",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("The Knotted Fellwood falls! A glowing branch drops from its remains.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                GiveGlowingBranch(player, "quest_knotted_branch");
            }
            else if (mobName.Contains("gnarled fellwood") && branch5 == null)
            {
                Current++;
                player.Out.SendMessage("A quest target has been slain!",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("The Gnarled Fellwood falls! A glowing branch drops from its remains.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                GiveGlowingBranch(player, "quest_gnarled_branch");
            }

            if (Current >= Target)
            {
                player.Out.SendMessage("All five corrupted fellwoods have been slain! Journey to Hadrian's Wall to face the final spirit.",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }

            base.OnKillMob(args);
        }

        private void GiveGlowingBranch(BTPlayer player, string branchId)
        {
            if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(branchId);
                if (itemTemplate != null)
                {
                    GameInventoryItem branch = GameInventoryItem.Create(itemTemplate);
                    WorldInventoryItem groundItem = player.CreateItemOnTheGround(branch);
                    if (groundItem != null)
                    {
                        groundItem.AddOwner(player);
                    }
                }
                return;
            }

            DbItemTemplate branchTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(branchId);
            if (branchTemplate != null)
            {
                GameInventoryItem branch = GameInventoryItem.Create(branchTemplate);
                player.ReceiveItem(null, branch);
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && (npc.Name.ToLower().Contains("hornbeam fellwood") || npc.Name.ToLower().Contains("silver oaken") || npc.Name.ToLower().Contains("gold oaken") ||
                                             npc.Name.ToLower().Contains("knotted fellwood") || npc.Name.ToLower().Contains("gnarled fellwood"));
        }
    }

    public class Step_DF_SlaySpirit : BlackthornQuestStep
    {
        public Step_DF_SlaySpirit(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Journey to Hadrian's Wall and defeat the spirit named Ceriallen that dwells at the ruined tower.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            if (args.Target.Name.ToLower().Contains("ceriallen"))
            {
                Current++;
                player.Out.SendMessage("The spirit of Ceriallen dissipates into the void!",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("The corruption binding the realm is shattered. The cult's power is broken.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("Return to your trainer in Camelot to complete your quest.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }

            base.OnKillMob(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name.Contains("Ceriallen");
        }
    }

    public class Step_DF_ReturnToTrainerFinal : BlackthornQuestStep
    {
        public Step_DF_ReturnToTrainerFinal(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to your trainer in Camelot with news of your victory over the corrupted druids.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            trainer.SayTo(wArgs, $"You have returned! Tell me, have you [succeeded] in your quest to end the druid conspiracy?");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_DepartedFellowship)) as Quest_TW_DepartedFellowship;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "succeeded":
                    RemoveQuestItems(wArgs);

                    trainer.SayTo(wArgs, $"Excellent work, {wArgs.Name}! The Church is most grateful for your service. " +
                                         $"You have broken the [chains] of the druid conspiracy and freed the realm from darkness. " +
                                         $"The cult's influence has been utterly destroyed.");
                    break;

                case "chains":
                    trainer.SayTo(wArgs, $"You have proven yourself a true champion of the Church. May your name be remembered " +
                                         $"for generations to come as the one who saved Albion from the druids' curse.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        private void RemoveQuestItems(BTPlayer player)
        {
            string[] questItemIds =
            [
                "quest_cadwallen_dagger",
                "quest_hornbeam_branch",
                "quest_silver_oaken_branch",
                "quest_golden_oaken_branch",
                "quest_knotted_branch",
                "quest_gnarled_branch"
            ];

            foreach (var itemId in questItemIds)
            {
                var item = player.Inventory.GetFirstItemByID(itemId, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (item != null)
                    player.Inventory.RemoveItem(item);
            }

            player.Out.SendMessage("You hand the sacrificial dagger and glowing branches to your trainer.",
                                  eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public static class Quest_TW_DepartedFellowship_Initializer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void InitializeQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(Quest_TW_DepartedFellowship.uuid));
                if (existingQuest != null)
                {
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == Quest_TW_DepartedFellowship.uuid) == false)
                        GameObject.AddDataQuestToCache(new Quest_TW_DepartedFellowship(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = Quest_TW_DepartedFellowship.QUEST_ID,
                    Name = "Departed Fellowship",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Stop Archdruid Cadwallen and the corrupted druid order.",
                    StoryText = "Druids of a corrupted order perform dark rituals in Campacorentin forest.",
                    AcceptText = "Speak with your Trainer to begin this quest.",
                    MaxCount = 1,
                    MinLevel = 1,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "Quest_TW_DepartedFellowship",
                    UUID = Quest_TW_DepartedFellowship.uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_DepartedFellowship).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = Quest_TW_DepartedFellowship.QUEST_ID,
                    Description = "Speak with your Trainer in Camelot",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_DepartedFellowship(dbQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize Quest_TW_DepartedFellowship: {ex.Message}", ex);
            }
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_DepartedFellowship initialized");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_DepartedFellowship unloaded");
        }
    }
}