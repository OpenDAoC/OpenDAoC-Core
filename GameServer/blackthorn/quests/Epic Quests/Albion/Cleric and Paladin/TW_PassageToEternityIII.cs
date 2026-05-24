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
using System.Threading;
using System.Timers;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_PtE3_SpeakWithClPaTrainer), Order = 1)]
    [QuestStep(typeof(Step_PtE3_SpeakWithBertieDracon), Order = 2)]
    [QuestStep(typeof(Step_PtE3_SpeakWithMistressAinsliee), Order = 3)]
    [QuestStep(typeof(Step_PtE3_FindEyeOfArawn), Order = 4)]
    [QuestStep(typeof(Step_PtE3_ReturnToMistressAinsliee), Order = 5)]
    [QuestStep(typeof(Step_PtE3_SpeakWithMagessAxton), Order = 6)]
    [QuestStep(typeof(Step_PtE3_SpeakWithAcleeMarlow), Order = 7)]
    [QuestStep(typeof(Step_PtE3_GiveRingToGramNechten), Order = 8)]
    [QuestStep(typeof(Step_PtE3_SlayBlueManAndRetrieveGlyph), Order = 9)]
    [QuestStep(typeof(Step_PtE3_GiveGlyphToGramNechten), Order = 10)]
    [QuestStep(typeof(Step_PtE3_SpeakWithMasterEadberth), Order = 11)]
    [QuestStep(typeof(Step_PtE3_DeliverMessageToRobenFraomar), Order = 12)]
    public class Quest_TW_PassageToEternityIII : BlackthornQuest
    {
        // TW - Passage to Eternity III
        public const int QUEST_ID = 700008;
        public const string uuid = "Quest_TW_PassageToEternityIII";

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public Quest_TW_PassageToEternityIII(DBRewardQuest dataQuest) : base(dataQuest) { }
        public Quest_TW_PassageToEternityIII(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest) : base(questingPlayer, charQuest, baseQuest) { }
        
        public override string Story
        {
            get
            {
                return "The darkness that plagued Albion runs deeper than anyone suspected. The Church believes that ancient forces, " +
                       "long dormant in the wild lands, have awakened. The Eye of Arawn, a cyclops of terrible power in Snowdonia, " +
                       "holds secrets that must be uncovered. Magess Axton of the Lethantis Association has been studying these dark forces, " +
                       "and Aclee Marlow in the tower of Caer Ulfwych possesses knowledge crucial to the Church's investigation. " +
                       "The Blue Man, a mysterious giant dwelling in a tower-like cave south of Caer Berkstead, guards a holy glyph " +
                       "that Gram Nechten of Castle Sauvage desperately seeks. Only through this final passage to eternity can you " +
                       "uncover the truth behind the corruption and bring hope back to the realm.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Journey through Albion to uncover the source of the darkness. Slay the Eye of Arawn in Snowdonia, " +
                       "seek counsel from Magess Axton and Aclee Marlow, deliver Aclee's ring to Gram Nechten, then venture " +
                       "into the tower-like cave to defeat the Blue Man and his giant companion to retrieve the holy glyph. " +
                       "Return the glyph to Gram Nechten, receive a message from Master Eadberth, and deliver it to Roben Fraomar.";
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

            if (player.HasFinishedQuest(typeof(Quest_TW_PassageToEternityII)) == 0)
                return false;

            return giver is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc is GameNPC questNpc && questNpc.Name == "Roben Fraomar";
        }

        public override void AbortQuest()
        {
            base.AbortQuest();
            
            var ring = m_questPlayer.Inventory.GetFirstItemByID("quest_aclee_marlows_ring", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (ring != null)
            {
                m_questPlayer.Inventory.RemoveItem(ring);
                m_questPlayer.Out.SendMessage("Aclee Marlow's Ring has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            var glyph = m_questPlayer.Inventory.GetFirstItemByID("quest_holy_glyph", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (glyph != null)
            {
                m_questPlayer.Inventory.RemoveItem(glyph);
                m_questPlayer.Out.SendMessage("The Holy Glyph has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }

        public static void InitializeQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(uuid));
                if (existingQuest != null)
                {
                    log.Info($"{uuid} already exists in database.");
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest?.UUID == uuid) == false)
                        GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternityIII(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = QUEST_ID,
                    Name = "Traveler's Way - Passage to Eternity III",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Uncover the source of darkness across Albion and recover the holy glyph.",
                    StoryText = "Ancient darkness stirs in the wild lands, and the Church sends you to uncover its source.",
                    AcceptText = "Speak with your trainer in Camelot City to begin this mission.",
                    MaxCount = 1,
                    MinLevel = 20,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "Quest_TW_PassageToEternityIII",
                    UUID = uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_PassageToEternityIII).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = QUEST_ID,
                    Description = "Speak with your trainer in Camelot to learn of the final passage.",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternityIII(dbQuest));

                log.Info($"{uuid} initialized in database.");
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize {uuid}: {ex.Message}", ex);
            }
        }
    }

    public static class Quest_TW_PassageToEternityIIIBootstrap
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Quest_TW_PassageToEternityIII.InitializeQuest();

            if (log.IsInfoEnabled)
                log.Info("Quest_TW_PassageToEternityIIIBootstrap initialized.");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
        }
    }

    public class Step_PtE3_SpeakWithClPaTrainer : BlackthornQuestStep
    {
        public Step_PtE3_SpeakWithClPaTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with your trainer in Camelot to learn of the final passage.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            trainer.SayTo(wArgs, $"Welcome, {wArgs.Name}. Your previous victories have not gone unnoticed by the Church. " +
                                 $"But there is one more [journey] you must undertake.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityIII)) as Quest_TW_PassageToEternityIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "journey":
                    trainer.SayTo(wArgs, $"The darkness you have fought runs deeper than we imagined. Ancient forces stir in the wild lands, " +
                                         $"and we need someone of your caliber to [investigate] these matters.");
                    break;

                case "investigate":
                    trainer.SayTo(wArgs, $"Bertie Dracon at Swanton Keep has been coordinating our efforts against these dark forces. " +
                                         $"Seek him out and learn what the Church requires of you. This final passage to eternity will test " +
                                         $"everything you have learned. Go now, and may the light [guide] you.");
                    break;

                case "guide":
                    trainer.SayTo(wArgs, $"Bertie Dracon awaits you at Swanton Keep. Do not delay, {wArgs.Name}.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public class Step_PtE3_SpeakWithBertieDracon : BlackthornQuestStep
    {
        public Step_PtE3_SpeakWithBertieDracon(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with Bertie Dracon at Swanton Keep.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Bertie Dracon")
                return;

            npc.SayTo(wArgs, $"Ah, {wArgs.Name}! Your reputation precedes you. The Church has need of your skills once more. " +
                            $"There is a [new threat] emerging from the wild lands.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Bertie Dracon")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityIII)) as Quest_TW_PassageToEternityIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "new threat":
                    npc.SayTo(wArgs, $"Ancient forces have awakened in Snowdonia. The Eye of Arawn, a cyclops of terrible power, " +
                                     $"has been spotted in the region. We believe it is connected to the [darkness] you have fought before.");
                    break;

                case "darkness":
                    npc.SayTo(wArgs, $"Mistress Ainsliee at Snowdonia Fortress has been monitoring the situation. She has vital information " +
                                     $"about the Eye of Arawn and its connection to the corruption plaguing our realm. Seek her out with [haste].");
                    break;

                case "haste":
                    npc.SayTo(wArgs, $"Travel to Snowdonia Fortress and speak with Mistress Ainsliee. She will guide you on your next steps. " +
                                     $"Go now, {wArgs.Name}, time is of the essence!");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Bertie Dracon";
        }
    }

    public class Step_PtE3_SpeakWithMistressAinsliee : BlackthornQuestStep
    {
        public Step_PtE3_SpeakWithMistressAinsliee(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Go to Mistress Ainsliee in Snowdonia Fortress.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Mistress Ainsliee")
                return;

            npc.SayTo(wArgs, $"You have returned, {wArgs.Name}. The situation has grown more dire since we last spoke. " +
                            $"The Eye of Arawn has been seen in the [wild lands].");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Mistress Ainsliee")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityIII)) as Quest_TW_PassageToEternityIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "wild lands":
                    npc.SayTo(wArgs, $"This cyclops is no ordinary beast. It is said to possess knowledge of the ancient darkness that " +
                                     $"corrupts our realm. The Eye of Arawn can be found southeast of Caer Hurbury in the [Snowdonia] region.");
                    break;

                case "Snowdonia":
                    npc.SayTo(wArgs, $"The cyclops is powerful but not invincible. Slay the Eye of Arawn and return to me with proof of your victory. " +
                                     $"This creature holds secrets that may help us understand the corruption we face. Be [careful], {wArgs.Name}.");
                    break;

                case "careful":
                    npc.SayTo(wArgs, $"The Eye of Arawn is a formidable opponent. Gather your strength and allies if needed. " +
                                     $"When the beast falls, return to me and we shall proceed with the next phase of this investigation.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Mistress Ainsliee";
        }
    }

    public class Step_PtE3_FindEyeOfArawn : BlackthornQuestStep
    {
        public Step_PtE3_FindEyeOfArawn(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Find and slay the Eye of Arawn in Snowdonia, southeast of Caer Hurbury.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            var currentQuest = player.IsDoingQuest(typeof(Quest_TW_PassageToEternityIII)) as Quest_TW_PassageToEternityIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (args.Target.Name.ToLower().Contains("eye of arawn"))
            {
                player.Out.SendMessage($"{args.Target.Name} has been slain! Return to Mistress Ainsliee at Snowdonia Fortress with news of your victory.",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("The Eye of Arawn falls before you, its ancient power fading into darkness!",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("Return to Mistress Ainsliee at Snowdonia Fortress with news of your victory.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                this.Quest.AdvanceQuestStep();
            }

            base.OnKillMob(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name.ToLower().Contains("eye of arawn") && target is GameNPC;
        }
    }

    public class Step_PtE3_ReturnToMistressAinsliee : BlackthornQuestStep
    {
        public Step_PtE3_ReturnToMistressAinsliee(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to Mistress Ainsliee in Snowdonia Fortress.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Mistress Ainsliee")
                return;

            npc.SayTo(wArgs, $"You have returned victorious! The Eye of Arawn has been [vanquished].");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Mistress Ainsliee")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityIII)) as Quest_TW_PassageToEternityIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "vanquished":
                    npc.SayTo(wArgs, $"Excellent work, {wArgs.Name}. But our investigation is not complete. The Church has learned that " +
                                     $"Magess Axton of the Lethantis Association in Campacorentin Forest has been studying these dark forces. " +
                                     $"She may have crucial [information].");
                    break;

                case "information":
                    npc.SayTo(wArgs, $"Travel to the Lethantis Association in Campacorentin Forest and seek out Magess Axton. " +
                                     $"She has been coordinating with the Church on this matter. She will guide you on the next [steps].");
                    break;

                case "steps":
                    npc.SayTo(wArgs, $"Go with my blessing, {wArgs.Name}. May the light continue to guide your path to eternity.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Mistress Ainsliee";
        }
    }

    public class Step_PtE3_SpeakWithMagessAxton : BlackthornQuestStep
    {
        public Step_PtE3_SpeakWithMagessAxton(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Travel to Magess Axton in the Lethantis Association in Campacorentin Forest.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Magess Axton")
                return;

            npc.SayTo(wArgs, $"Greetings, {wArgs.Name}. The Church has informed me of your coming. I have been studying the dark forces " +
                            $"that plague our realm, and I believe there is a [connection] we must investigate.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Magess Axton")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityIII)) as Quest_TW_PassageToEternityIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "connection":
                    npc.SayTo(wArgs, $"Aclee Marlow, a scholar who resides at the top of the tower in Caer Ulfwych here in Campacorentin Forest, " +
                                     $"possesses an artifact of great importance. He has agreed to [assist] the Church in this matter.");
                    break;

                case "assist":
                    npc.SayTo(wArgs, $"Seek out Aclee Marlow at the top of the tower in Caer Ulfwych. He will provide you with something " +
                                     $"that must be delivered to Gram Nechten in Castle Sauvage. This is [critical] to our investigation.");
                    break;

                case "critical":
                    npc.SayTo(wArgs, $"Go now, {wArgs.Name}. Time is of the essence. Aclee Marlow awaits you at the tower.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Magess Axton";
        }
    }

    public class Step_PtE3_SpeakWithAcleeMarlow : BlackthornQuestStep
    {
        public Step_PtE3_SpeakWithAcleeMarlow(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "See Aclee Marlow at the top of the tower in Caer Ulfwych in Campacorentin Forest.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Aclee Marlow")
                return;

            npc.SayTo(wArgs, $"Ah, you must be the one Magess Axton spoke of. I have something of great importance for you. " +
                            $"This [ring] must reach Gram Nechten in Castle Sauvage.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Aclee Marlow")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityIII)) as Quest_TW_PassageToEternityIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "ring":
                    var existingRing = wArgs.Inventory.GetFirstItemByID("quest_aclee_marlows_ring", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (existingRing == null)
                    {
                        if (!wArgs.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                        {
                            npc.SayTo(wArgs, $"Your inventory is full! Clear some space and return to me.");
                            return;
                        }

                        DbItemTemplate ringTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_aclee_marlows_ring");
                        if (ringTemplate != null)
                        {
                            GameInventoryItem ring = GameInventoryItem.Create(ringTemplate);
                            if (wArgs.ReceiveItem(npc, ring))
                            {
                                npc.SayTo(wArgs, $"This ring is a key to unlocking ancient knowledge. Gram Nechten in Castle Sauvage awaits it. " +
                                                $"He will know what must be done next. Go with haste, {wArgs.Name}!");
                                wArgs.Out.SendMessage("You have received Aclee Marlow's Ring! Take it to Gram Nechten in Castle Sauvage.",
                                                     eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                                this.Quest.AdvanceQuestStep();
                            }
                        }
                    }
                    else
                    {
                        npc.SayTo(wArgs, $"You already have my ring. Take it to Gram Nechten in Castle Sauvage.");
                    }
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Aclee Marlow";
        }
    }

    public class Step_PtE3_GiveRingToGramNechten : BlackthornQuestStep
    {
        public Step_PtE3_GiveRingToGramNechten(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Give Aclee Marlow's Ring to Gram Nechten in Castle Sauvage.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Gram Nechten")
                return;

            var ring = wArgs.Inventory.GetFirstItemByID("quest_aclee_marlows_ring", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (ring != null)
            {
                npc.SayTo(wArgs, $"Ah, you bring Aclee's ring! This is excellent news. Give me the [ring] and I will explain what must be done next.");
            }
            else
            {
                npc.SayTo(wArgs, $"Have you retrieved Aclee Marlow's ring? I cannot proceed without it.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Gram Nechten")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityIII)) as Quest_TW_PassageToEternityIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "ring":
                    var ring = wArgs.Inventory.GetFirstItemByID("quest_aclee_marlows_ring", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (ring != null)
                    {
                        wArgs.Inventory.RemoveItem(ring);
                        wArgs.Out.SendMessage("You hand Aclee Marlow's Ring to Gram Nechten.", 
                                             eChatType.CT_Loot, eChatLoc.CL_SystemWindow);

                        npc.SayTo(wArgs, $"Perfect! This ring confirms what I suspected. There is a being known as the Blue Man who dwells in a " +
                                         $"tower-like cave south of Caer Berkstead. He guards a holy glyph of immense power. You must retrieve this [glyph].");
                    }
                    break;

                case "glyph":
                    npc.SayTo(wArgs, $"The Blue Man is a giant of considerable strength, and he does not dwell alone. A giant companion guards him. " +
                                     $"You will need to slay both to retrieve the holy glyph. This will not be an easy [task].");
                    break;

                case "task":
                    npc.SayTo(wArgs, $"The glyph will be released when you defeat the giant companion. Gather allies if you must, for this is a dangerous " +
                                     $"undertaking. When you have the holy glyph, return to me immediately. Go now, {wArgs.Name}, and may fortune favor you!");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Gram Nechten";
        }
    }

    public class Step_PtE3_SlayBlueManAndRetrieveGlyph : BlackthornQuestStep
    {
        private List<GameNPC> additionalCompanion = new List<GameNPC>();
        private bool companionSpawned = false;

        public Step_PtE3_SlayBlueManAndRetrieveGlyph(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Kill the Blue Man and his giant companion in the tower-like cave south of Caer Berkstead";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            var targetName = args.Target.Name.ToLower();

            if (targetName.Contains("blue man companion"))
            {
                player.Out.SendMessage($"{args.Target.Name} has been slain! Return to Gram Nechten in Castle Sauvage with the holy glyph.",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"The {args.Target.Name} has been defeated! The holy glyph is now within your reach!",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                GiveQuestItem(player);
            }
            else if (targetName.Contains("blue man"))
            {
                player.Out.SendMessage("A quest target has been slain!",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"The {args.Target.Name} falls before you!",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                PtE3_SpawnCompanion(args.Target as GameNPC, player);
            }

            base.OnKillMob(args);
        }

        private void PtE3_SpawnCompanion(GameNPC originalGiant, BTPlayer player)
        {
            try
            {
                for (int i = 0; i < 1; i++)
                {
                    GameNPC companion = new GameNPC
                    {
                        Name = "Blue Man Companion",
                        Model = originalGiant.Model,
                        Size = originalGiant.Size,
                        Level = (byte)(originalGiant.Level - 2),
                        Realm = originalGiant.Realm,
                        CurrentRegionID = originalGiant.CurrentRegionID,
                        X = originalGiant.X + Util.Random(-200, 200),
                        Y = originalGiant.Y + Util.Random(-200, 200),
                        Z = originalGiant.Z,
                        Heading = (ushort)Util.Random(0, 4095)
                    };

                    companion.Strength = originalGiant.Strength;
                    companion.Constitution = originalGiant.Constitution;
                    companion.Dexterity = originalGiant.Dexterity;
                    companion.Quickness = originalGiant.Quickness;
                    companion.Intelligence = originalGiant.Intelligence;
                    companion.Piety = originalGiant.Piety;
                    companion.Empathy = originalGiant.Empathy;
                    companion.Charisma = originalGiant.Charisma;

                    companion.MaxHealth = originalGiant.MaxHealth;
                    companion.Health = companion.MaxHealth;

                    StandardMobBrain brain = new StandardMobBrain
                    {
                        AggroLevel = 90,
                        AggroRange = 500
                    };

                    companion.SetOwnBrain(brain);

                    if (companion.AddToWorld())
                    {
                        brain.AddToAggroList(player, 100);
                        additionalCompanion.Add(companion);
                        companion.StartAttack(player);
                    }
                }
            }
            catch (System.Exception ex)
            {
                player.Out.SendMessage($"Passage to Eternity EPIC: ERROR spawning additional Templars: {ex.Message}",
                                      eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void GiveQuestItem(BTPlayer player)
        {
            var existingItem = player.Inventory.GetFirstItemByID("quest_holy_glyph", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (existingItem == null)
            {
                if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    player.Out.SendMessage("Your inventory is full! The holy glyph has been dropped on the ground.",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_holy_glyph");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem glyph = GameInventoryItem.Create(itemTemplate);
                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(glyph);
                        if (groundItem != null)
                        {
                            groundItem.AddOwner(player);
                        }
                    }
                    return;
                }

                DbItemTemplate glyphTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_holy_glyph");
                if (glyphTemplate != null)
                {
                    GameInventoryItem glyph = GameInventoryItem.Create(glyphTemplate);
                    if (player.ReceiveItem(null, glyph))
                    {
                        player.Out.SendMessage("You have received the Holy Glyph! Return it to Gram Nechten in Castle Sauvage.",
                                              eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        this.Quest.AdvanceQuestStep();
                    }
                    else
                    {
                        player.Out.SendMessage("Your inventory is full! The holy glyph has been dropped on the ground.",
                                              eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(glyph);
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
            if (args.Item.Id_nb == "quest_holy_glyph")
            {
                Player.Out.SendMessage("You have received the Holy Glyph! Return it to Gram Nechten in Castle Sauvage.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_holy_glyph")
            {
                Player.Out.SendMessage("You have collected the Holy Glyph! Return it to Gram Nechten in Castle Sauvage.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return (target.Name.ToLower().Contains("blue man") || target.Name.ToLower().Contains("blue man companion")) && target is GameNPC;
        }
    }

    public class Step_PtE3_GiveGlyphToGramNechten : BlackthornQuestStep
    {
        public Step_PtE3_GiveGlyphToGramNechten(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Give the holy glyph to Gram Nechten in Castle Sauvage.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Gram Nechten")
                return;

            var glyph = wArgs.Inventory.GetFirstItemByID("quest_holy_glyph", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (glyph != null)
            {
                npc.SayTo(wArgs, $"You have returned with the holy glyph! This is a great victory, {wArgs.Name}. Give me the [glyph].");
            }
            else
            {
                npc.SayTo(wArgs, $"Have you retrieved the holy glyph? I cannot complete the ritual without it.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Gram Nechten")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityIII)) as Quest_TW_PassageToEternityIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "glyph":
                    var glyph = wArgs.Inventory.GetFirstItemByID("quest_holy_glyph", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (glyph != null)
                    {
                        wArgs.Inventory.RemoveItem(glyph);
                        wArgs.Out.SendMessage("You hand the Holy Glyph to Gram Nechten.", 
                                             eChatType.CT_Loot, eChatLoc.CL_SystemWindow);

                        npc.SayTo(wArgs, $"Excellent! This glyph holds the key to understanding the ancient darkness. Now, you must travel to " +
                                         $"Caer Witrin and seek out Master Eadberth. He has been expecting you and has a [message] for you to deliver.");
                    }
                    break;

                case "message":
                    npc.SayTo(wArgs, $"Master Eadberth in Caer Witrin will provide you with a message that must be delivered to Roben Fraomar in Cornwall Station. " +
                                     $"This is the final step in your passage to eternity. Go now, {wArgs.Name}, and complete this sacred task!");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Gram Nechten";
        }
    }

    public class Step_PtE3_SpeakWithMasterEadberth : BlackthornQuestStep
    {
        public Step_PtE3_SpeakWithMasterEadberth(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "See Master Eadberth in Caer Witrin to receive a message.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Master Eadberth")
                return;

            npc.SayTo(wArgs, $"Ah, {wArgs.Name}! Gram Nechten informed me of your approach. You have walked a difficult path, " +
                            $"but your journey is nearly [complete].");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Master Eadberth")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityIII)) as Quest_TW_PassageToEternityIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "complete":
                    npc.SayTo(wArgs, $"I have a message that must be delivered to Roben Fraomar in Cornwall Station. She resides on the floor in a room there. " +
                                     $"This message contains vital information about the [darkness] you have fought.");
                    break;

                case "darkness":
                    npc.SayTo(wArgs, $"Roben Fraomar will know what to do with this information. She is a trusted agent of the Church and has been awaiting " +
                                     $"news of your success. Take this message to her, and your [passage to eternity] will be complete.");
                    break;

                case "passage to eternity":
                    npc.SayTo(wArgs, $"Travel to Cornwall Station and find Roben Fraomar. Deliver my message to her, and the Church's investigation will be complete. " +
                                     $"Go now, {wArgs.Name}, and may the light shine upon your final steps!");
                    wArgs.Out.SendMessage("Master Eadberth has entrusted you with a message for Roben Fraomar in Cornwall Station.",
                                         eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Master Eadberth";
        }
    }

    public class Step_PtE3_DeliverMessageToRobenFraomar : BlackthornQuestStep
    {
        public Step_PtE3_DeliverMessageToRobenFraomar(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Take the message to Roben Fraomar in Cornwall Station.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Roben Fraomar")
                return;

            npc.SayTo(wArgs, $"Welcome, {wArgs.Name}. I have been expecting you. Master Eadberth sent word of your [arrival].");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Roben Fraomar")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityIII)) as Quest_TW_PassageToEternityIII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "arrival":
                    var holyglyph = wArgs.Inventory.GetFirstItemByID("quest_holy_glyph", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                    if (holyglyph != null)
                    {
                        wArgs.Inventory.RemoveItem(holyglyph);
                        wArgs.Out.SendMessage("You hand the Holy Glyph to your trainer.",
                                             eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    }
                    npc.SayTo(wArgs, $"You have completed the passage to eternity, {wArgs.Name}. Through your [courage] and faith, you have uncovered the source " +
                                     $"of the darkness plaguing Albion and dealt decisive blows against it. The Eye of Arawn, the Blue Man, and their allies have fallen. " +
                                     $"The holy glyph you retrieved will aid the Church in protecting our realm from future corruption.");
                    wArgs.Out.SendMessage("Roben Fraomar receives Master Eadberth's message with great interest.",
                                         eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    break;

                case "courage":
                    npc.SayTo(wArgs, $"The Church is deeply grateful for your service. You have walked the passage to eternity and emerged victorious. " +
                                     $"May the light forever guide your path, champion of Albion!");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Roben Fraomar";
        }
    }

    public static class Quest_TW_PassageToEternityIII_Initializer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void InitializeQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(Quest_TW_PassageToEternityIII.uuid));
                if (existingQuest != null)
                {
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == Quest_TW_PassageToEternityIII.uuid) == false)
                        GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternityIII(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = Quest_TW_PassageToEternityIII.QUEST_ID,
                    Name = "Passage to Eternity III",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Uncover ancient forces, retrieve the holy glyph from the Blue Man.",
                    StoryText = "The darkness runs deeper than suspected. Ancient forces have awakened.",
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
                    Creator = "Quest_TW_PassageToEternityIII",
                    UUID = Quest_TW_PassageToEternityIII.uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_PassageToEternityIII).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = Quest_TW_PassageToEternityIII.QUEST_ID,
                    Description = "Speak with your Trainer in Camelot",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternityIII(dbQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize Quest_TW_PassageToEternityIII: {ex.Message}", ex);
            }
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_PassageToEternityIII initialized");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_PassageToEternityIII unloaded");
        }
    }
}
