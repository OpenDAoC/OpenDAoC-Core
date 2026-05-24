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
    [QuestStep(typeof(Step_PtE_SpeakWithClPaTrainer), Order = 1)]
    [QuestStep(typeof(Step_PtE_SpeakWithSisterDeane), Order = 2)]
    [QuestStep(typeof(Step_PtE_SeekOutTemplars), Order = 3)]
    [QuestStep(typeof(Step_PtE_MeetBertieDracon), Order = 4)]
    [QuestStep(typeof(Step_PtE_LearnPassageToEternity), Order = 5)]
    [QuestStep(typeof(Step_PtE_DefendStonehengeBarrows), Order = 6)]
    [QuestStep(typeof(Step_PtE_ReturnToTrainer), Order = 7)]
    public class Quest_TW_PassageToEternity : BlackthornQuest
    {
        // TW - Passage to Eternity
        public const int QUEST_ID = 700007;
        public const string uuid = "Quest_TW_PassageToEternity";

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public Quest_TW_PassageToEternity(DBRewardQuest dataQuest) : base(dataQuest) { }
        public Quest_TW_PassageToEternity(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest) : base(questingPlayer, charQuest, baseQuest) { }
        
        public override string Story
        {
            get
            {
                return "A new evil has emerged in Albion, corrupting even the faithful Templars who once guarded the sacred sites. " +
                       "Sister Deane at Vetusta Abbey has witnessed this darkness spreading and seeks aid from the Church. " +
                       "The corrupted Templars near Hadrian's Wall and the Hibernian portal keep have fallen from grace, " +
                       "twisted by an unknown malevolence. You must investigate this corruption, retrieve evidence of their fall, " +
                       "and seek the wisdom of Bertie Dracon at Swanton Keep to understand the passage to eternity that can cleanse " +
                       "this evil. Finally, you must defend the tomb of Uther in the Stonehenge Barrows from those Templars " +
                       "who seek to defile it. Only through faith and strength can Albion be saved from this spreading darkness.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Investigate the corrupted Templars near Hadrian's Wall. Retrieve a Templar focus gem and bring it to " +
                       "Bertie Dracon at Swanton Keep. Learn of the passage to eternity, then defend the Stonehenge Barrows from " +
                       "the defiling Templars. Return to your trainer when the tomb of Uther is secured.";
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

            if (player.HasFinishedQuest(typeof(Quest_TW_DepartedFellowship)) == 0)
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
            var gem = m_questPlayer.Inventory.GetFirstItemByID("quest_templar_focus_gem", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (gem != null)
            {
                m_questPlayer.Inventory.RemoveItem(gem);
                m_questPlayer.Out.SendMessage("The Templar focus gem has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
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
                        GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternity(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = QUEST_ID,
                    Name = "Traveler's Way - Passage to Eternity",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Investigate and stop the corruption of Albion's Templars.",
                    StoryText = "A new corruption has spread among the Templars and threatens Albion's sacred places.",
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
                    Creator = "Quest_TW_PassageToEternity",
                    UUID = uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_PassageToEternity).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = QUEST_ID,
                    Description = "Speak with your trainer and learn of the new evil.",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternity(dbQuest));

                log.Info($"{uuid} initialized in database.");
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize {uuid}: {ex.Message}", ex);
            }
        }
    }

    public static class Quest_TW_PassageToEternityBootstrap
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Quest_TW_PassageToEternity.InitializeQuest();

            if (log.IsInfoEnabled)
                log.Info("Quest_TW_PassageToEternityBootstrap initialized.");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
        }
    }

    public class Step_PtE_SpeakWithClPaTrainer : BlackthornQuestStep
    {
        public Step_PtE_SpeakWithClPaTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with your trainer and learn of the new evil.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            trainer.SayTo(wArgs, $"Greetings, {wArgs.Name}. Dark tidings have reached us from Vetusta Abbey. " +
                                 $"Sister Deane speaks of a [new evil] that plagues our realm.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternity)) as Quest_TW_PassageToEternity;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "new evil":
                    trainer.SayTo(wArgs, $"Something sinister corrupts even the most faithful among us. The Templars themselves " +
                                         $"have fallen to this darkness. You must [investigate] this matter at once.");
                    break;

                case "investigate":
                    trainer.SayTo(wArgs, $"Travel to Vetusta Abbey and seek out Sister Deane. She awaits aid from the Church. " +
                                         $"Go north from Camelot's gate, then turn left. The abbey will be before you. " +
                                         $"Go now, and may the light guide your [path].");
                    break;

                case "path":
                    trainer.SayTo(wArgs, $"Sister Deane will explain the full extent of this corruption. Report to her with haste.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer;
        }
    }

    public class Step_PtE_SpeakWithSisterDeane : BlackthornQuestStep
    {
        public Step_PtE_SpeakWithSisterDeane(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak to Sister Deane at Vetusta Abbey near Humberton Village.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Sister Deane")
                return;

            npc.SayTo(wArgs, $"Thank the gods the Church has sent someone! A terrible [corruption] spreads through our faithful defenders.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Sister Deane")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternity)) as Quest_TW_PassageToEternity;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "corruption":
                    npc.SayTo(wArgs, $"The Templars who guard the sacred places have been twisted by darkness. " +
                                     $"Even those near the Hibernian portal keep in Hadrian's Wall have turned from the light. " +
                                     $"Some can also be found in the [Barrows].");
                    break;

                case "Barrows":
                    npc.SayTo(wArgs, $"You must seek out these fallen Templars and learn what evil could be strong enough " +
                                     $"to lead them astray. They appear neutral, but speak to one and they will reveal their [true nature].");
                    break;

                case "true nature":
                    npc.SayTo(wArgs, $"When you approach a Templar, they will attack you, " +
                                     $"revealing their corruption. Slay one and retrieve their focus gem. " +
                                     $"The Templars are strong, be careful. You can find them in Hadrian's Wall, " +
                                     $"near a broken tower. Bring me proof of their [fall].");
                    break;

                case "fall":
                    npc.SayTo(wArgs, $"Once you have the Templar focus gem, seek out Bertie Dracon at Swanton Keep. " +
                                     $"He has knowledge of how to combat this darkness. Go with my blessing, {wArgs.Name}.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Sister Deane";
        }
    }

    public class Step_PtE_SeekOutTemplars : BlackthornQuestStep
    {
        public Step_PtE_SeekOutTemplars(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Interact with Templars near the Hibernian portal keep in Hadrian's Wall.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || !npc.Name.ToLower().Contains("templar"))
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternity)) as Quest_TW_PassageToEternity;
            if (currentQuest == null || currentQuest.CurrentGoal != this)

            wArgs.Out.SendMessage("As you approach the Templar, they suddenly lunge at you with a dark aura! They have been corrupted by an unknown evil!", 
                                 eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            
            npc.StartAttack(wArgs);

            base.OnInteractWithNPC(args);
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            if (args.Target.Name.ToLower().Contains("templar"))
            {
                player.Out.SendMessage($"{args.Target.Name} has been slain! Return to Bertie Dracon at Swanton Keep with the focus gem.",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("The corrupted Templar falls before you, their dark aura fading.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                
                GiveQuestItem(player);
            }

            base.OnKillMob(args);
        }

        private void GiveQuestItem(BTPlayer player)
        {
            var existingItem = player.Inventory.GetFirstItemByID("quest_templar_focus_gem", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (existingItem == null)
            {
                if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    player.Out.SendMessage("Your inventory is full! The Templar focus gem has been dropped on the ground.",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_templar_focus_gem");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem gem = GameInventoryItem.Create(itemTemplate);
                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(gem);
                        if (groundItem != null)
                        {
                            groundItem.AddOwner(player);
                        }
                    }
                    return;
                }

                DbItemTemplate gemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_templar_focus_gem");
                if (gemTemplate != null)
                {
                    GameInventoryItem gem = GameInventoryItem.Create(gemTemplate);
                    if (player.ReceiveItem(null, gem))
                    {
                        player.Out.SendMessage("You have received a Templar focus gem! Take it to Bertie Dracon at Swanton Keep.",
                                              eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        this.Quest.AdvanceQuestStep();
                    }
                    else
                    {
                        player.Out.SendMessage("Your inventory is full! The Templar focus gem has been dropped on the ground.",
                                              eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(gem);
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
            if (args.Item.Id_nb == "quest_templar_focus_gem")
            {
                Player.Out.SendMessage("You have received the Templar focus gem! Take it to Bertie Dracon at Swanton Keep.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_templar_focus_gem")
            {
                Player.Out.SendMessage("You have collected the Templar focus gem! Take it to Bertie Dracon at Swanton Keep.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name.ToLower().Contains("templar") && target is GameNPC;
        }
    }

    public class Step_PtE_MeetBertieDracon : BlackthornQuestStep
    {
        public Step_PtE_MeetBertieDracon(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Meet with Bertie Dracon at Swanton Keep. Hand him the Templar focus gem.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Bertie Dracon")
                return;

            var gem = wArgs.Inventory.GetFirstItemByID("quest_templar_focus_gem", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (gem != null)
            {
                npc.SayTo(wArgs, $"Ah, you carry the taint of corruption with you. Give me the [gem] and I will examine it.");
            }
            else
            {
                npc.SayTo(wArgs, $"Have you retrieved the Templar focus gem? I cannot help you without it.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Bertie Dracon")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternity)) as Quest_TW_PassageToEternity;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "gem":
                    var gem = wArgs.Inventory.GetFirstItemByID("quest_templar_focus_gem", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (gem != null)
                    {
                        wArgs.Inventory.RemoveItem(gem);
                        wArgs.Out.SendMessage("You hand the Templar focus gem to Bertie Dracon.", 
                                             eChatType.CT_Loot, eChatLoc.CL_SystemWindow);

                        npc.SayTo(wArgs, $"This darkness... it runs deeper than I feared. The corruption seeps into the very " +
                                         $"essence of their faith. But there is hope. You want to hear about the [passage to eternity]?");
                        this.Quest.AdvanceQuestStep();
                    }
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Bertie Dracon";
        }
    }

    public class Step_PtE_LearnPassageToEternity : BlackthornQuestStep
    {
        public Step_PtE_LearnPassageToEternity(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with Bertie Dracon at Swanton Keep. Ask him of the passage to eternity.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Bertie Dracon")
                return;

            npc.SayTo(wArgs, $"You seek knowledge of the [passage to eternity]? Then listen well, for time grows short.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Bertie Dracon")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternity)) as Quest_TW_PassageToEternity;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "passage to eternity":
                    npc.SayTo(wArgs, $"The passage to eternity is not merely the absence of darkness, but the active pursuit of light. " +
                                     $"These corrupted Templars have abandoned this path, and now they [threaten] our most sacred places.");
                    break;

                case "threaten":
                    npc.SayTo(wArgs, $"The Stonehenge Barrows, where King Uther rests, is under assault. Templars seek to defile " +
                                     $"his tomb near the Vigilant Souls. You must travel there with [haste] to protect the passage to eternity.");
                    break;

                case "haste":
                    npc.SayTo(wArgs, $"So long as you once carried the Templar focus gem, you will sense when they are near. " +
                                    $"Find the Templars defiling Uther's tomb and slay them all. More will come when you engage the first. " +
                                    $"Only through strength and faith can you [prevail].");
                    break;

                case "prevail":
                    npc.SayTo(wArgs, $"When the tomb is secured, return to your trainer in Camelot. They will know of your victory. " +
                                     $"Go now, and walk the passage to eternity!");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Bertie Dracon";
        }
    }

    public class Step_PtE_DefendStonehengeBarrows : BlackthornQuestStep
    {
        private List<GameNPC> additionalTemplars = new List<GameNPC>();
        private bool templarsSpawned = false;

        public Step_PtE_DefendStonehengeBarrows(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 3; // Kill the first Templar plus 2 additional ones
        }

        public override string Description
        {
            get
            {
                return $"Enter Stonehenge Barrows and slay the fallen warriors ({Current}/{Target})";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            if ((args.Target.Name.ToLower().Contains("corrupted templar") || args.Target.Name.ToLower().Contains("fallen warrior")) && args.Target.CurrentZone.ID == 19)
            {
                Current++;
                player.Out.SendQuestListUpdate();
                if (!templarsSpawned && Current == 1)
                {
                    player.Out.SendMessage("As the Templar falls, two more emerge from the shadows!",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    SpawnAdditionalTemplars(args.Target as GameNPC, player);
                    templarsSpawned = true;

                }
                else if (Current >= Target)
                {
                    player.Out.SendMessage("The tomb of Uther is secured! The corrupted Templars have been vanquished.",
                                          eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage("Return to your trainer in Camelot to report your victory.",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                }
            }

            base.OnKillMob(args);
        }

        private void SpawnAdditionalTemplars(GameNPC originalTemplar, BTPlayer player)
        {
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    GameNPC templar = new GameNPC
                    {
                        Name = "Corrupted Templar",
                        Model = originalTemplar.Model,
                        Size = originalTemplar.Size,
                        Level = originalTemplar.Level,
                        Realm = originalTemplar.Realm,
                        CurrentRegionID = originalTemplar.CurrentRegionID,
                        X = originalTemplar.X + Util.Random(-200, 200),
                        Y = originalTemplar.Y + Util.Random(-200, 200),
                        Z = originalTemplar.Z,
                        Heading = (ushort)Util.Random(0, 4095)
                    };

                    templar.Strength = originalTemplar.Strength;
                    templar.Constitution = originalTemplar.Constitution;
                    templar.Dexterity = originalTemplar.Dexterity;
                    templar.Quickness = originalTemplar.Quickness;
                    templar.Intelligence = originalTemplar.Intelligence;
                    templar.Piety = originalTemplar.Piety;
                    templar.Empathy = originalTemplar.Empathy;
                    templar.Charisma = originalTemplar.Charisma;

                    templar.MaxHealth = originalTemplar.MaxHealth;
                    templar.Health = templar.MaxHealth;

                    StandardMobBrain brain = new StandardMobBrain
                    {
                        AggroLevel = 90,
                        AggroRange = 500
                    };

                    templar.SetOwnBrain(brain);

                    if (templar.AddToWorld())
                    {
                        brain.AddToAggroList(player, 100);
                        additionalTemplars.Add(templar);
                        templar.StartAttack(player);
                    }
                }
            }
            catch (System.Exception ex)
            {
                player.Out.SendMessage($"Passage to Eternity EPIC: ERROR spawning additional Templars: {ex.Message}",
                                      eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return (target.Name.ToLower().Contains("fallen warrior")) && target.Name.ToLower().Contains("corrupted templar") && target is GameNPC;
        }
    }

    public class Step_PtE_ReturnToTrainer : BlackthornQuestStep
    {
        public Step_PtE_ReturnToTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to your trainer in Camelot to report your victory.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            trainer.SayTo(wArgs, $"Welcome back, {wArgs.Name}! I sense the light has [triumphed] over darkness once more.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternity)) as Quest_TW_PassageToEternity;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "triumphed":
                    var gem = wArgs.Inventory.GetFirstItemByID("quest_templar_focus_gem", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (gem != null)
                    {
                        wArgs.Inventory.RemoveItem(gem);
                        wArgs.Out.SendMessage("The Templar focus gem has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    }

                    trainer.SayTo(wArgs, $"The tomb of Uther is safe, and the corrupted Templars have been vanquished. " +
                                         $"You have walked the passage to eternity and proven yourself worthy of the Church's highest regard. " +
                                         $"Albion is safer because of your courage and faith. Well done, {wArgs.Name}!");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public static class Quest_TW_PassageToEternity_Initializer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void InitializeQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(Quest_TW_PassageToEternity.uuid));
                if (existingQuest != null)
                {
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == Quest_TW_PassageToEternity.uuid) == false)
                        GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternity(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = Quest_TW_PassageToEternity.QUEST_ID,
                    Name = "Passage to Eternity",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Investigate the corruption of the Templars and defend the tomb of Uther.",
                    StoryText = "A new evil has emerged corrupting faithful Templars.",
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
                    Creator = "Quest_TW_PassageToEternity",
                    UUID = Quest_TW_PassageToEternity.uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_PassageToEternity).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = Quest_TW_PassageToEternity.QUEST_ID,
                    Description = "Speak with your Trainer in Camelot",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternity(dbQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize Quest_TW_PassageToEternity: {ex.Message}", ex);
            }
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_PassageToEternity initialized");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_PassageToEternity unloaded");
        }
    }
}
