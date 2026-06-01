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
    [QuestStep(typeof(Step_PtE2_SpeakWithClPaTrainer), Order = 1)]
    [QuestStep(typeof(Step_PtE2_SlayTheCyhraeth), Order = 2)]
    [QuestStep(typeof(Step_PtE2_SpeakWithMistressAinsliee), Order = 3)]
    [QuestStep(typeof(Step_PtE2_SlayTheSockburnWorm), Order = 4)]
    [QuestStep(typeof(Step_PtE2_ReturnToTrainer), Order = 5)]
    public class Quest_TW_PassageToEternityII : BlackthornQuest
    {
        // TW - Passage to Eternity II
        public const int QUEST_ID = 700009;
        public const string uuid = "Quest_TW_PassageToEternityII";

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public Quest_TW_PassageToEternityII(DBRewardQuest dataQuest) : base(dataQuest) { }
        public Quest_TW_PassageToEternityII(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest) : base(questingPlayer, charQuest, baseQuest) { }
        
        public override string Story
        {
            get
            {
                return "The Church believes the cyhraeth of the Pennine Mountains may be involved with the evil that led members " +
                       "away from the light of Camelot. These dark creatures have been seen in the wild lands, their mournful cries " +
                       "echoing through the mountains. But an even greater threat lurks beneath the surface of the mountains, the Sockburn worm, " +
                       "a massive beast that stirs in the depths of the Pennine Mountains. The Church seeks proof of these dark " +
                       "connections and tasks you with facing both of these threats. Only through courage and faith can you complete " +
                       "this passage to eternity and bring evidence of these evils back to Camelot.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "The Church suspects the cyhraeth of the Pennine Mountains are connected to the darkness plaguing Albion. " +
                       "Slay one of these creatures, then speak with Mistress Ainsliee at the Snowdonia border keep. Next, track down " +
                       "and defeat the Sockburn worm to retrieve its tooth as proof. Return the wormtooth to your trainer when your task is complete.";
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

            if (player.HasFinishedQuest(typeof(Quest_TW_PassageToEternity)) == 0)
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
            var wormtooth = m_questPlayer.Inventory.GetFirstItemByID("quest_worm_tooth", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (wormtooth != null)
            {
                m_questPlayer.Inventory.RemoveItem(wormtooth);
                m_questPlayer.Out.SendMessage("The Sockburn Wormtooth has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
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
                        GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternityII(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = QUEST_ID,
                    Name = "Traveler's Way - Passage to Eternity II",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Track the cyhraeth and slay the Sockburn worm.",
                    StoryText = "The Church suspects deeper corruption in the Pennine Mountains and sends you to confront it.",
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
                    Creator = "Quest_TW_PassageToEternityII",
                    UUID = uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_PassageToEternityII).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = QUEST_ID,
                    Description = "Speak with your trainer to learn of the Church's suspicions.",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternityII(dbQuest));

                log.Info($"{uuid} initialized in database.");
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize {uuid}: {ex.Message}", ex);
            }
        }
    }

    public static class Quest_TW_PassageToEternityIIBootstrap
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Quest_TW_PassageToEternityII.InitializeQuest();

            if (log.IsInfoEnabled)
                log.Info("Quest_TW_PassageToEternityIIBootstrap initialized.");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
        }
    }

    public class Step_PtE2_SpeakWithClPaTrainer : BlackthornQuestStep
    {
        public Step_PtE2_SpeakWithClPaTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with your trainer to learn of the Church's suspicions.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            trainer.SayTo(wArgs, $"Welcome back, {wArgs.Name}. The Church has further need of your services. " +
                                 $"We believe the darkness you fought before has deeper [roots] than we first suspected.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityII)) as Quest_TW_PassageToEternityII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "roots":
                    trainer.SayTo(wArgs, $"The cyhraeth of the Pennine Mountains, those wailing spirits of the dead may be involved " +
                                         $"with the evil that led our faithful astray. We need [proof] of their connection.");
                    break;

                case "proof":
                    trainer.SayTo(wArgs, $"Travel to the Pennine Mountains in the frontiers and seek out the cyhraeth. " +
                                         $"They can be found northeast of Caer Hurbury. Slay one of these creatures, but do not tarry, " +
                                         $"the Church has yet another [task] for you to perform.");
                    break;

                case "task":
                    trainer.SayTo(wArgs, $"After you have dealt with the cyhraeth, make haste to the Snowdonia border keep. " +
                                         $"Mistress Ainsliee awaits there with further instructions. Go now, and may the light protect you.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer npc && npc.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public class Step_PtE2_SlayTheCyhraeth : BlackthornQuestStep
    {
        public Step_PtE2_SlayTheCyhraeth(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = Util.Random(5);
        }

        public override string Description
        {
            get
            {
                return "Slay cyhraeths in the Pennine Mountains to learn of their connection.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            if (args.Target.Name.ToLower().Contains("cyhraeth"))
            {

                Current++;

                if (Current >= Target)
                {
                    player.Out.SendMessage("The cyhraeth's wail fades into silence as it falls. Its connection to the darkness is undeniable.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage("Seek out Mistress Ainsliee at the Snowdonia border keep for your next task.",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage($"{args.Target.Name} has been slain! Return to Mistress Ainsliee at the Snowdonia Fortress.",
                                          eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                }
                else
                {
                    player.Out.SendMessage("The cyhraeth's wail grows louder and louder, its connection to the darkness is undeniable.",
                                         eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }

            base.OnKillMob(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name.ToLower().Contains("cyhraeth") && target is GameNPC;
        }
    }

    public class Step_PtE2_SpeakWithMistressAinsliee : BlackthornQuestStep
    {
        public Step_PtE2_SpeakWithMistressAinsliee(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak to Mistress Ainsliee at the Snowdonia border keep.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Mistress Ainsliee")
                return;

            npc.SayTo(wArgs, $"Ah, you must be the one the Church sent. I have been expecting you. " +
                            $"The cyhraeth were but a symptom of a greater [evil] that lurks in these mountains.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Mistress Ainsliee")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityII)) as Quest_TW_PassageToEternityII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "evil":
                    npc.SayTo(wArgs, $"The Sockburn worm, a massive creature that dwells beneath the Pennine Mountains. " +
                                     $"Its very presence corrupts the land and draws dark spirits like the cyhraeth to this region. " +
                                     $"The Church needs [proof] of this beast's existence.");
                    break;

                case "proof":
                    npc.SayTo(wArgs, $"You must find and slay the Sockburn worm. Sightings have been reported just north and east " +
                                     $"of Caer Berkstead within the Pennine Mountains. Travelers speak of the ground [shifting] beneath their feet.");
                    break;

                case "shifting":
                    npc.SayTo(wArgs, $"The worm emerges in the afternoon hours. When you feel the ground shift beneath you, be ready, " +
                                     $"the beast is near. It is a formidable foe. Slay it and retrieve one of its teeth. " +
                                     $"Return the wormtooth to your trainer in Camelot as [proof of your victory].");
                    break;

                case "proof of your victory":
                    npc.SayTo(wArgs, $"The wormtooth will serve as evidence of the corruption plaguing these mountains. " +
                                     $"Be wary, the worm is powerful, but I sense you have the strength to prevail. Go with my blessing, {wArgs.Name}.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Mistress Ainsliee";
        }
    }

    public class Step_PtE2_SlayTheSockburnWorm : BlackthornQuestStep
    {
        public Step_PtE2_SlayTheSockburnWorm(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Find and slay the Sockburn worm in the Pennine Mountains and retrieve its tooth.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            if (args.Target.Name.ToLower().Contains("sockburn worm"))
            {
                player.Out.SendMessage($"{args.Target.Name} has been slain! Return to your trainer in Camelot with the wormtooth.",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("The massive Sockburn worm writhes in its death throes before collapsing to the earth!",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                
                GiveQuestItem(player);
            }

            base.OnKillMob(args);
        }

        private void GiveQuestItem(BTPlayer player)
        {
            var existingItem = player.Inventory.GetFirstItemByID("quest_worm_tooth", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (existingItem == null)
            {
                if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    player.Out.SendMessage("Your inventory is full! The Sockburn wormtooth has been dropped on the ground.",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_worm_tooth");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem wormtooth = GameInventoryItem.Create(itemTemplate);
                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(wormtooth);
                        if (groundItem != null)
                        {
                            groundItem.AddOwner(player);
                        }
                    }
                    return;
                }

                DbItemTemplate toothTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_worm_tooth");
                if (toothTemplate != null)
                {
                    GameInventoryItem wormtooth = GameInventoryItem.Create(toothTemplate);
                    if (player.ReceiveItem(null, wormtooth))
                    {
                        player.Out.SendMessage("You have received the Sockburn wormtooth! Return it to your trainer in Camelot.",
                                              eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        this.Quest.AdvanceQuestStep();
                    }
                    else
                    {
                        player.Out.SendMessage("Your inventory is full! The Sockburn wormtooth has been dropped on the ground.",
                                              eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(wormtooth);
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
            if (args.Item.Id_nb == "quest_worm_tooth")
            {
                Player.Out.SendMessage("You have received the Sockburn wormtooth! Return it to your trainer in Camelot.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_worm_tooth")
            {
                Player.Out.SendMessage("You have collected the Sockburn wormtooth! Return it to your trainer in Camelot.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name.ToLower().Contains("sockburn worm") && target is GameNPC;
        }
    }

    public class Step_PtE2_ReturnToTrainer : BlackthornQuestStep
    {
        public Step_PtE2_ReturnToTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return the wormtooth to your trainer in Camelot.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var wormtooth = wArgs.Inventory.GetFirstItemByID("quest_worm_tooth", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (wormtooth != null)
            {
                trainer.SayTo(wArgs, $"You have returned, {wArgs.Name}! I can sense your [triumph] over the darkness.");
            }
            else
            {
                trainer.SayTo(wArgs, $"Have you retrieved the Sockburn wormtooth? Return to me when you have proof of your victory.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityII)) as Quest_TW_PassageToEternityII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "triumph":
                    var wormtooth = wArgs.Inventory.GetFirstItemByID("quest_worm_tooth", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (wormtooth != null)
                    {
                        wArgs.Inventory.RemoveItem(wormtooth);
                        wArgs.Out.SendMessage("You hand the Sockburn wormtooth to your trainer.", 
                                             eChatType.CT_Loot, eChatLoc.CL_SystemWindow);

                        trainer.SayTo(wArgs, $"Remarkable! The Sockburn worm has been slain, and the cyhraeth dealt with. " +
                                             $"The Church is most grateful for your service, {wArgs.Name}. You have proven yourself " +
                                             $"worthy of walking the passage to eternity. The darkness that plagued the Pennine Mountains " +
                                             $"has been confronted, and Albion is safer for your courage. Well done!");
                        this.Quest.AdvanceQuestStep();
                    }
                    else
                    {
                        trainer.SayTo(wArgs, $"You do not have the wormtooth. Return when you have defeated the Sockburn worm.");
                    }
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public static class Quest_TW_PassageToEternityII_Initializer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void InitializeQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(Quest_TW_PassageToEternityII.uuid));
                if (existingQuest != null)
                {
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == Quest_TW_PassageToEternityII.uuid) == false)
                        GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternityII(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = Quest_TW_PassageToEternityII.QUEST_ID,
                    Name = "Passage to Eternity II",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Face the cyhraeth and slay the Sockburn worm in the Pennine Mountains.",
                    StoryText = "The Church believes the cyhraeth may be involved with dark forces.",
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
                    Creator = "Quest_TW_PassageToEternityII",
                    UUID = Quest_TW_PassageToEternityII.uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_PassageToEternityII).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = Quest_TW_PassageToEternityII.QUEST_ID,
                    Description = "Speak with your Trainer in Camelot",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternityII(dbQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize Quest_TW_PassageToEternityII: {ex.Message}", ex);
            }
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_PassageToEternityII initialized");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_PassageToEternityII unloaded");
        }
    }
}
