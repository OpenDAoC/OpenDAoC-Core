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
using log4net;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Timers;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_SpeakWithLadyWinchell), Order = 1)]
    [QuestStep(typeof(Step_DefeatTheGuards), Order = 2)]
    [QuestStep(typeof(Step_ReturnToCamelot), Order = 3)]
    [QuestStep(typeof(Step_DeliverToBattlePlans), Order = 4)]

    public class Quest_TW_ListOfDenial : BlackthornQuest
    {
        //Traveler's Way -- List of Denial
        public const int QUEST_ID = 700003;
        public const string uuid = "Quest_TW_ListOfDenial";

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public Quest_TW_ListOfDenial(DBRewardQuest dataQuest)
            : base(dataQuest)
        {

        }

        public Quest_TW_ListOfDenial(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {

        }

        public override string Story
        {
            get
            {
                return "In the heart of Camelot, Lady Winchell brings you a dire matter of security. Two corrupt guards have stolen " +
                       "the realm's most precious tactical documents - the battle plans for defending Camelot itself. These traitorous soldiers " +
                       "plan to flee through the Castle Sauvage portal, timing their escape for when the next contingent of warriors passes through. " +
                       "You must journey to Castle Sauvage, locate these two guards, and prevent their escape by any means necessary. " +
                       "Once you have recovered the battle plans, return them to Lady Winchell in Camelot. She will then direct you to Scribe Veral, " +
                       "keeper of the royal archives, to ensure the plans are properly secured and documented.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Find and defeat two corrupt guards near Castle Sauvage who have stolen Camelot's battle plans. " +
                       "Recover the plans and return them to Lady Winchell in Camelot. Then deliver them to Scribe Veral in the palace archives.";
            }
        }

        // This method is called when the quest is being offered
        public override bool CanObjectStartQuest(GameObject obj)
        {
            // Camelot City
            if (obj.CurrentRegionID != 10)
                return false;

            if (obj is GameNPC npc && npc.Name == "Lady Winchell")
                return true;

            return false;
        }

        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            if (!base.CheckQuestQualification(giver, player)) return false;

            if (player.HasFinishedQuest(typeof(Quest_TW_ChurchAid)) == 0)
                return false;

            return giver is GameNPC npc && npc.Name == "Lady Winchell";
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc.Name == "Scribe Veral" && npc is GameNPC;
        }

        public override void AbortQuest()
        {
            base.AbortQuest();
            
            // Remove quest items
            var plans = m_questPlayer.Inventory.GetFirstItemByID("quest_battle_plans", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

            if (plans != null)
            {
                m_questPlayer.Inventory.RemoveItem(plans);
                m_questPlayer.Out.SendMessage("The Battle Plans have been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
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
                        GameObject.AddDataQuestToCache(new Quest_TW_ListOfDenial(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = QUEST_ID,
                    Name = "Traveler's Way - List of Denial",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Recover Camelot's stolen battle plans from traitors.",
                    StoryText = "Lady Winchell has asked you to recover stolen battle plans before traitors can escape with them.",
                    AcceptText = "Speak with Lady Winchell in Camelot to begin this mission.",
                    MaxCount = 1,
                    MinLevel = 20,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "Quest_TW_ListOfDenial",
                    UUID = uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_ListOfDenial).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = QUEST_ID,
                    Description = "Speak with Lady Winchell in Camelot.",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_ListOfDenial(dbQuest));

                log.Info($"{uuid} initialized in database.");
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize {uuid}: {ex.Message}", ex);
            }
        }
    }

    public static class Quest_TW_ListOfDenialBootstrap
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Quest_TW_ListOfDenial.InitializeQuest();

            if (log.IsInfoEnabled)
                log.Info("Quest_TW_ListOfDenialBootstrap initialized.");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
        }
    }

    public class Step_SpeakWithLadyWinchell : BlackthornQuestStep
    {
        public Step_SpeakWithLadyWinchell(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with Lady Winchell in Camelot's Cleric Guild to learn of the stolen battle plans.";
            }
        }
        
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Lady Winchell")
                return;

            npc.SayTo(wArgs, $"Ah, {wArgs.Name}, I am grateful you have come. A grave matter has befallen our realm, " +
                             $"and I fear only you can help us. The Church's most [sacred trust] has been violated.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Lady Winchell")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_ListOfDenial)) as Quest_TW_ListOfDenial;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "sacred trust":
                    npc.SayTo(wArgs, $"Two of our own guards men we trusted to protect Camelot have betrayed us. " +
                                     $"They have stolen the [battle plans] that detail our realm's most vital defenses.");
                    break;
                    
                case "battle plans":
                    npc.SayTo(wArgs, $"These are no mere documents, {wArgs.Name}. They contain the complete tactical knowledge " +
                                     $"of how Camelot defends itself. In enemy hands, our kingdom could fall. " +
                                     $"These traitorous guards plan to escape through the [Castle Sauvage] portal.");
                    break;

                case "Castle Sauvage":
                    npc.SayTo(wArgs, $"They will attempt their escape when the next group of warriors passes through the portal. " +
                                     $"You must journey there immediately and [stop] them before they can flee with our secrets.");
                    break;

                case "stop":
                    npc.SayTo(wArgs, $"Find them to the left of Castle Sauvage's entrance. They are stationed some distance apart, " +
                                     $"but be warned, they aid each other in combat. If one is threatened, the other will come to their aid. " +
                                     $"There may be a [priest] with them as well. Defeat them all and bring the battle plans back to me.");                  
                    break;

                case "priest":
                    npc.SayTo(wArgs, $"If a priest stands among them, they may have sought aid from the Church itself a betrayal " +
                                     $"most foul. Do not hesitate. Our realm's security depends on your swift action. Go now!");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }
        
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Lady Winchell";
        }
    }

    public class Step_DefeatTheGuards : BlackthornQuestStep
    {
        private bool FirstGuardKilled
        {
            get
            {
                string value = Quest.GetDQCustomProperty($"step{ID}_firstGuardKilled");
                return value == "true";
            }
            set
            {
                Quest.SetDQCustomProperty($"step{ID}_firstGuardKilled", value.ToString().ToLower());
            }
        }

        private bool SecondGuardKilled
        {
            get
            {
                string value = Quest.GetDQCustomProperty($"step{ID}_secondGuardKilled");
                return value == "true";
            }
            set
            {
                Quest.SetDQCustomProperty($"step{ID}_secondGuardKilled", value.ToString().ToLower());
            }
        }

        private bool DwarvenPriestKilled
        {
            get
            {
                string value = Quest.GetDQCustomProperty($"step{ID}_dwarvenPriestKilled");
                return value == "true";
            }
            set
            {
                Quest.SetDQCustomProperty($"step{ID}_dwarvenPriestKilled", value.ToString().ToLower());
            }
        }

        public Step_DefeatTheGuards(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 3; // Both guards and the priest must be defeated
        }

        public override string Description
        {
            get
            {
                int guardsKilled = (FirstGuardKilled ? 1 : 0) + (SecondGuardKilled ? 1 : 0);
                int priestKilled = DwarvenPriestKilled ? 1 : 0;
                return $"Travel to Castle Sauvage and defeat the corrupt guards ({guardsKilled}/2) and the dwarven priest ({priestKilled}/1).";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            string targetName = args.Target.Name.ToLower();

            // Check for convert guard
            if (targetName.Contains("convert guard"))
            {
                if (!FirstGuardKilled)
                {
                    FirstGuardKilled = true;
                    Current++;
                    int guardsKilled = 1;
                    player.Out.SendMessage($"You have defeated one of the traitorous guards! ({guardsKilled}/2 guards defeated)", 
                                          eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage($"You have defeated one of the traitorous guards! ({guardsKilled}/2 guards defeated)",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    player.Out.SendQuestListUpdate();
                }
                else if (FirstGuardKilled && !SecondGuardKilled)
                {
                    SecondGuardKilled = true;
                    Current++;
                    player.Out.SendMessage($"The second and last traitorous guard falls!",
                                          eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage($"The second and last traitorous guard falls!",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    player.Out.SendQuestListUpdate();
                }
            }
            // Check for dwarven priest
            else if (targetName.Contains("dwarven priest"))
            {
                if (!DwarvenPriestKilled)
                {
                    DwarvenPriestKilled = true;
                    Current++;
                    player.Out.SendMessage($"The dwarven priest has been defeated!", 
                                          eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    player.Out.SendQuestListUpdate();
                }
            }

            // Check if all three are defeated
            if (FirstGuardKilled && SecondGuardKilled && DwarvenPriestKilled)
            {
                player.Out.SendMessage($"All traitors have been defeated! The battle plans are now within your reach.", 
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);

                var existingItem = player.Inventory.GetFirstItemByID("quest_battle_plans", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (existingItem == null)
                {
                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_battle_plans");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem plans = GameInventoryItem.Create(itemTemplate);

                        if (player.ReceiveItem(args.Target, plans))
                        {
                            // Quest will advance with OnGiveItemToPlayer event
                            return;
                        }
                        else
                        {
                            player.Out.SendMessage("Your inventory is full! The Battle Plans has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                            WorldInventoryItem groundItem = player.CreateItemOnTheGround(plans);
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
            if (args.Item.Id_nb == "quest_battle_plans")
            {
                // Only advance if all three enemies are defeated
                if (FirstGuardKilled && SecondGuardKilled && DwarvenPriestKilled)
                {
                    Player.Out.SendMessage("You have collected the Battle Plans from the corrupt guards!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                }
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_battle_plans")
            {
                // Only advance if all three enemies are defeated
                if (FirstGuardKilled && SecondGuardKilled && DwarvenPriestKilled)
                {
                    Player.Out.SendMessage("You have collected the Battle Plans from the corrupt guards!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                }
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name.ToLower().Contains("convert guard") && target is GameNPC;
        }
    }

    public class Step_ReturnToCamelot : BlackthornQuestStep
    {
        public Step_ReturnToCamelot(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to Lady Winchell in Camelot with the recovered battle plans.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.ChangeZone && eventArgs is ChangeZoneEventArgs args)
            {
                if (Player != null && Player.CurrentRegionID == 10)
                {
                    // Region 10 is Camelot
                    var plans = Player.Inventory.GetFirstItemByID("quest_battle_plans", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (plans != null)
                    {
                        Player.Out.SendMessage("You have returned to Camelot with the battle plans. Find Lady Winchell in the Cleric Guild.", 
                                              eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                }
            }
            base.OnDoAction(action, eventArgs);
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Lady Winchell")
                return;

            var plans = wArgs.Inventory.GetFirstItemByID("quest_battle_plans", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (plans != null)
            {
                npc.SayTo(wArgs, $"By the grace of the gods, you have succeeded! You have [recovered] our precious battle plans!");
            }
            else
            {
                npc.SayTo(wArgs, $"Where are the battle plans, {wArgs.Name}? Have you defeated the guards?");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Lady Winchell")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_ListOfDenial)) as Quest_TW_ListOfDenial;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "recovered":
                    var plans = wArgs.Inventory.GetFirstItemByID("quest_battle_plans", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (plans != null)
                    {
                        wArgs.Inventory.RemoveItem(plans);
                        wArgs.Out.SendMessage("You hand the battle plans to Lady Winchell.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        
                        npc.SayTo(wArgs, $"~Lady Winchell examines the plans carefully~");
                        npc.SayTo(wArgs, $"The seals are intact, and the documents appear unharmed. Your swift action has saved our realm " +
                                         $"from a catastrophe beyond measure. Now, these must be secured in the royal archives. " +
                                         $"I shall arrange for you to meet with [Scribe Veral], who oversees our most sensitive documents.");
                    }
                    break;

                case "Scribe Veral":
                    npc.SayTo(wArgs, $"Scribe Veral can be found near the Name Registrar in the palace. Speak with him and present " +
                                     $"yourself as the one who recovered the battle plans. The Church and all of Camelot owe you a debt of gratitude.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Lady Winchell";
        }
    }

    public class Step_DeliverToBattlePlans : BlackthornQuestStep
    {
        public Step_DeliverToBattlePlans(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Locate Scribe Veral in the palace archives and deliver the battle plans to him for safekeeping.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Scribe Veral")
                return;

            npc.SayTo(wArgs, $"Greetings, {wArgs.Name}. Lady Winchell has sent word that you are the [hero] " +
                             $"who recovered our precious battle plans. Is this true?");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Scribe Veral")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_ListOfDenial)) as Quest_TW_ListOfDenial;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "hero":
                    npc.SayTo(wArgs, $"Then your reputation precedes you. Lady Winchell informed me of your [deeds] at Castle Sauvage. " +
                                     $"Those traitorous guards could have doomed us all. The realm owes you its gratitude.");
                    break;

                case "deeds":
                    npc.SayTo(wArgs, $"You have shown courage and loyalty to Camelot in its hour of greatest need. " +
                                     $"The battle plans will be secured within these archives, locked away where no traitor can access them. " +
                                     $"Your actions have truly made a [difference].");
                    break;

                case "difference":         
                    npc.SayTo(wArgs, $"Go forth knowing that the realm is safer because of your heroic actions. " +
                                     $"May the light of righteousness guide your path always, {wArgs.Name}.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Scribe Veral";
        }
    }

    public static class Quest_TW_ListOfDenial_Initializer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void InitializeQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(Quest_TW_ListOfDenial.uuid));
                if (existingQuest != null)
                {
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == Quest_TW_ListOfDenial.uuid) == false)
                        GameObject.AddDataQuestToCache(new Quest_TW_ListOfDenial(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = Quest_TW_ListOfDenial.QUEST_ID,
                    Name = "List of Denial",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Recover stolen battle plans from traitors at Castle Sauvage.",
                    StoryText = "Treacherous guards have stolen vital battle plans from Castle Sauvage.",
                    AcceptText = "Speak with Lady Winchell and recover the battle plans.",
                    MaxCount = 1,
                    MinLevel = 1,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "Quest_TW_ListOfDenial",
                    UUID = Quest_TW_ListOfDenial.uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_ListOfDenial).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = Quest_TW_ListOfDenial.QUEST_ID,
                    Description = "Speak with Lady Winchell at Castle Sauvage",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_ListOfDenial(dbQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize Quest_TW_ListOfDenial: {ex.Message}", ex);
            }
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_ListOfDenial initialized");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_ListOfDenial unloaded");
        }
    }
}