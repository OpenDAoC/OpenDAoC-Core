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
    [QuestStep(typeof(Step_TravelToCastleSauvage), Order = 2)]
    [QuestStep(typeof(Step_DefeatTheGuards), Order = 3)]
    [QuestStep(typeof(Step_ReturnToCamelot), Order = 4)]
    [QuestStep(typeof(Step_DeliverToBattlePlans), Order = 5)]

    public class Quest_TW_ListOfDenial : BlackthornQuest
    {
        //Traveler's Way -- List of Denial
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
                    this.Quest.AdvanceQuestStep();
                    break;

                case "priest":
                    npc.SayTo(wArgs, $"If a priest stands among them, they may have sought aid from the Church itself a betrayal " +
                                     $"most foul. Do not hesitate. Our realm's security depends on your swift action. Go now!");
                    break;
            }
        }
        
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Lady Winchell";
        }
    }

    public class Step_TravelToCastleSauvage : BlackthornQuestStep
    {
        public Step_TravelToCastleSauvage(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Travel to Castle Sauvage and locate the two corrupt guards.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.EnterNPCArea && eventArgs is EnterNPCAreaEventArgs args)
            {
                if (args.Area.Name.Contains("Castle Sauvage"))
                {
                    Player.Out.SendMessage("You have arrived at Castle Sauvage. Look to the left of the castle entrance for the corrupt guards.",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    Player.Out.SendMessage("The guards are stationed some distance apart but remain vigilant! They will aid each other in combat.",
                                         eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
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

            npc.SayTo(wArgs, $"The guards await you at Castle Sauvage. They will be standing to the left of the castle entrance. " +
                             $"Do not let them escape through the portal!");
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Lady Winchell";
        }
    }

    public class Step_DefeatTheGuards : BlackthornQuestStep
    {
        private bool firstGuardKilled = false;
        private bool secondGuardKilled = false;

        public Step_DefeatTheGuards(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 2; // Both guards must be defeated
        }

        public override string Description
        {
            get
            {
                int killed = (firstGuardKilled ? 1 : 0) + (secondGuardKilled ? 1 : 0);
                return $"Defeat the two corrupt guards near Castle Sauvage ({killed}/2).";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            // Check for either corrupt guard
            if (args.Target.Name.ToLower().Contains("corrupt guard"))
            {
                if (!firstGuardKilled)
                {
                    firstGuardKilled = true;
                    Current++;
                    player.Out.SendMessage($"You have defeated one of the traitorous guards!", 
                                          eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);   
                }
                else if (!secondGuardKilled)
                {
                    secondGuardKilled = true;
                    Current++;
                    player.Out.SendMessage($"The second guard falls! The battle plans are now within your reach.", 
                                          eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);

                    var existingItem = player.Inventory.GetFirstItemByID("quest_battle_plans", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (existingItem == null)
                    {
                        // Check inventory space first
                        if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                        {
                            player.Out.SendMessage("Your inventory is full! Clear space to receive the Battle Plans.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        else
                        {
                            player.Out.SendMessage("The Battle Plans has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                            WorldInventoryItem groundItem = player.CreateItemOnTheGround(existingItem);
                            if (groundItem != null)
                            {
                                groundItem.AddOwner(player);
                            }
                        }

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
            }

            base.OnKillMob(args);
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_battle_plans")
            {
                Player.Out.SendMessage("You have collected the Battle Plans from the corrupt guards!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_battle_plans")
            {
                Player.Out.SendMessage("You have collected the Battle Plans from the corrupt guards!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name.ToLower().Contains("corrupt guard") && target is GameNPC;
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
}