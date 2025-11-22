using Blackthorn.GS;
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
using NLog.Targets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_SpeakWithEsmondForDagger), Order = 1)]
    [QuestStep(typeof(Step_TravelToLyonesseAndFindTower), Order = 2)]
    [QuestStep(typeof(Step_DefeatNamedDemons), Order = 3)]
    [QuestStep(typeof(Step_PerformRitualAtTower), Order = 4)]
    [QuestStep(typeof(Step_ReturnToMasterFerowl), Order = 5)]

    public class Quest_TW_SymbolOfTheBrokenIV : BlackthornQuest
    {
        //Traveler's Way -- Symbol of the Broken IV (Epic 11)
        public Quest_TW_SymbolOfTheBrokenIV(DBRewardQuest dataQuest)
            : base(dataQuest)
        {

        }

        public Quest_TW_SymbolOfTheBrokenIV(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {

        }

        public override string Story
        {
            get
            {
                return "At long last, you have reached the 50th season of your training. Esmond at the Cornwall Station holds the final piece of the puzzle, " +
                       "knowledge of a fallen tower in Lyonesse where Morgana herself manifests her dark power. Armed with the jeweled ritual dagger, you must " +
                       "journey to this cursed place, defeat her demonic guardians, and perform a sacred ritual to banish the necromantic ties that bind it. " +
                       "Master Ferowl awaits your report in Cotswold, and your class trainer in Camelot holds your ultimate reward, the epic armor that marks " +
                       "you as a true champion of Albion.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Speak with Esmond at Cornwall Station when you reach level 50. Receive the ritual dagger if needed, then travel to Lyonesse " +
                       "to find the fallen tower. Defeat Bechard and Silcharde (the named demons), kill all tiny demons that spawn, perform the ritual " +
                       "within the tower to cleanse it, report to Master Ferowl in Cotswold, then claim your epic armor from your class trainer in Camelot.";
            }
        }

        public override bool CanObjectStartQuest(GameObject obj)
        {
            // Cornwall Station (Region 1 = Cornwall)
            if (obj.CurrentRegionID != 1)
                return false;

            return obj.Name == "Veteran Guardsman Esmond" && obj is GameNPC;
        }

        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            if (!base.CheckQuestQualification(giver, player)) return false;

            // Must be level 50
            if (player.Level < 50)
                return false;

            // Must have completed Symbol of the Broken III
            bool hasCompletedSymbolOTBIII = false;
            foreach (AbstractQuest q in player.GetFinishedQuests())
            {
                if (q.Name == "Symbol of the Broken III (Epic 10)" || (q is DQRewardQ dq && dq.ID == 8012))
                {
                    hasCompletedSymbolOTBIII = true;
                    return giver.Name == "Veteran Guardsman Esmond" && giver is GameNPC;
                }
            }

            if (!hasCompletedSymbolOTBIII)
                return false;

            return false;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }

        public override void AbortQuest()
        {
            base.AbortQuest();

            // Remove quest dagger if quest is aborted
            var dagger = m_questPlayer.Inventory.GetFirstItemByID("quest_jeweled_ritual_dagger", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (dagger != null)
            {
                m_questPlayer.Inventory.RemoveItem(dagger);
                m_questPlayer.Out.SendMessage("The Jeweled Ritual Dagger has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }
    }

    public class Step_SpeakWithEsmondForDagger : BlackthornQuestStep
    {
        public Step_SpeakWithEsmondForDagger(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with Veteran Guardsman Esmond at the Cornwall Station.";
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
                var dagger = wArgs.Inventory.GetFirstItemByID("quest_jeweled_ritual_dagger", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (dagger != null)
                {
                    npc.SayTo(wArgs, $"Ah, {wArgs.Name}! I see you still carry the jeweled ritual dagger. Excellent. You are ready to hear of the [fallen tower].");
                }
                else
                {
                    npc.SayTo(wArgs, $"Welcome back, {wArgs.Name}. You have reached the 50th season of your training! You are now ready for the knowledge I promised. " +
                                     $"But first, I must ask, did you give the jeweled ritual dagger to Lidmann Halsey during your previous quest? If so, would you like it [back]?");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBrokenIV)) as Quest_TW_SymbolOfTheBrokenIV;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc.Name == "Veteran Guardsman Esmond")
            {
                switch (args.Text)
                {
                    case "back":
                        var existingDagger = wArgs.Inventory.GetFirstItemByID("quest_jeweled_ritual_dagger", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (existingDagger != null)
                        {
                            npc.SayTo(wArgs, $"You already have the ritual dagger with you. Let us speak of the [fallen tower].");
                        }
                        else
                        {
                            // Check inventory space
                            if (!wArgs.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                            {
                                wArgs.Out.SendMessage("Your inventory is full! Clear space to receive the Jeweled Ritual Dagger.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                return;
                            }

                            DbItemTemplate daggerTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_jeweled_ritual_dagger");
                            if (daggerTemplate != null)
                            {
                                GameInventoryItem dagger = GameInventoryItem.Create(daggerTemplate);
                                wArgs.ReceiveItem(npc, dagger);
                                npc.SayTo(wArgs, $"Here is the jeweled ritual dagger. Keep it safe, you will need it for what lies ahead. Now let me tell you of the [fallen tower].");
                            }
                        }
                        break;

                    case "fallen tower":
                        var hasDagger = wArgs.Inventory.GetFirstItemByID("quest_jeweled_ritual_dagger", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (hasDagger == null)
                        {
                            npc.SayTo(wArgs, $"You must have the ritual dagger before I can continue. Do you need it [back]?");
                            return;
                        }

                        npc.SayTo(wArgs, $"In Lyonesse, there stands a fallen tower near the Telamon road, past the Danaoian Farmers. " +
                                         $"This tower has become a focal point of Morgana's dark power. " +
                                         $"Two powerful demons named Bechard and Silcharde guard it, and Morgana herself [appears] there.");
                        break;

                    case "appears":
                        npc.SayTo(wArgs, $"Morgana will manifest atop the tower but do not attack her! She will not engage you during this encounter. " +
                                         $"Instead, focus on defeating Bechard and Silcharde. Root or mesmerize one demon while your group fights the other. " +
                                         $"When the first falls, [tiny demons] will spawn.");
                        break;

                    case "tiny demons":
                        npc.SayTo(wArgs, $"When you defeat one named demon, a swarm of tiny demons will appear and fly around the tower. " +
                                         $"Slay them all, then defeat the second named demon. More tiny demons will spawn. " +
                                         $"Once both named demons and all their minions are defeated, Morgana will depart with a proclamation that echoes across the zone. " +
                                         $"Then you must [cleanse] the tower.");
                        break;

                    case "cleanse":
                        npc.SayTo(wArgs, $"Once all demons are slain and the area is clear, stand next to the tower itself. " +
                                         $"You will repeatedly sense that 'the tower is clear of necromantic ties!' " +
                                         $"The ritual dagger will consume this energy. When the cleansing is complete, the dagger will dissolve, " +
                                         $"and a sense of calm will settle about you. Your journal will then update. " +
                                         $"Return to Master Ferowl in Cotswold to report your [success].");
                        break;

                    case "success":
                        npc.SayTo(wArgs, $"May the light of Albion guide you, {wArgs.Name}. This is the culmination of all your training. " +
                                         $"Gather your allies, cleanse that tower, and prove yourself worthy of the epic armor that awaits you in Camelot. " +
                                         $"Remember: Do not attack Morgana! Focus on Bechard and Silcharde and their demonic minions.");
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

    public class Step_TravelToLyonesseAndFindTower : BlackthornQuestStep
    {
        public Step_TravelToLyonesseAndFindTower(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Travel to Lyonesse and find the fallen tower near the Telamon road, past the Danaoian Farmers.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.ChangeZone && eventArgs is ChangeZoneEventArgs args)
            {
                if (Player != null && Player.CurrentRegionID == 239)
                {
                    // Check if player is actually in Lyonesse zone (Zone ID 10)
                    if (Player.CurrentZone != null && Player.CurrentZone.ID == 10)
                    {
                        Player.Out.SendMessage("You have arrived in Lyonesse. Follow the Telamon road past the Danaoian Farmers until you see a fallen tower with demons and Morgana.", 
                                              eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        Player.Out.SendMessage("Follow the Telamon road past the Danaoian Farmers until you see a fallen tower.",
                                             eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                        this.Quest.AdvanceQuestStep();
                    }
                }
            }
            base.OnDoAction(action, eventArgs);
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Veteran Guardsman Esmond")
            {
                npc.SayTo(wArgs, $"The fallen tower is in Lyonesse, near the Telamon road. Follow it past the Danaoian Farmers and you will find it guarded by Bechard and Silcharde.");
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Veteran Guardsman Esmond" && target is GameNPC;
        }
    }

    public class Step_DefeatNamedDemons : BlackthornQuestStep
    {
        private bool bechardKilled = false;
        private bool silchardeKilled = false;

        public Step_DefeatNamedDemons(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 2; // Both Bechard and Silcharde must be killed
        }

        public override string Description
        {
            get
            {
                int killed = (bechardKilled ? 1 : 0) + (silchardeKilled ? 1 : 0);
                return $"Defeat Bechard and Silcharde at the fallen tower ({killed}/2).";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            // Check if Bechard was killed
            if (args.Target.Name == "Bechard" && !bechardKilled)
            {
                bechardKilled = true;
                Current++;
                
                // Bechard spawns tiny demons immediately upon death (handled by MorganaBechardSilcharde.cs Die() method)
                player.Out.SendMessage("Bechard has fallen! A swarm of tiny demons is spawning around the tower!", 
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("Kill all the tiny demons before engaging Silcharde!", 
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                
                // If both are now dead, advance to next step
                if (bechardKilled && silchardeKilled)
                {
                    player.Out.SendMessage("Both named demons have been defeated! Continue killing all remaining tiny demons until Morgana departs.", 
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                }
            }
            // Check if Silcharde was killed
            else if (args.Target.Name == "Silcharde" && !silchardeKilled)
            {
                silchardeKilled = true;
                Current++;
                
                // Silcharde spawns tiny demons immediately upon death (handled by MorganaBechardSilcharde.cs Die() method)
                player.Out.SendMessage("Silcharde has fallen! A swarm of tiny demons is spawning around the tower!", 
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("Kill all the tiny demons before engaging Bechard!", 
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                
                // If both are now dead, advance to next step
                if (bechardKilled && silchardeKilled)
                {
                    player.Out.SendMessage("Both named demons have been defeated! Continue killing all remaining tiny demons until Morgana departs.", 
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                }
            }

            base.OnKillMob(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return (target.Name == "Bechard" || target.Name == "Silcharde") && target is GameNPC;
        }
    }

    public class Step_KillTinyDemons : BlackthornQuestStep
    {
        public Step_KillTinyDemons(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Kill all tiny demonic minions around the tower. Morgana will depart when the area is clear.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            // The MorganaBechardSilcharde.cs script tracks demon kills automatically
            // When all demons are killed and conditions met, Morgana broadcasts the message
            // We check if the encounter is complete by looking at the static variables
            
            if (args.Target.Name == "demonic minion")
            {
                // Check if all conditions are met from the Morgana encounter
                if (Morgana.BechardMinionCount > 0 && 
                    Morgana.BechardDemonicMinionsCount >= 10 && 
                    Morgana.SilchardeMinionCount > 0 && 
                    Morgana.SilchardeDemonicMinionsCount >= 10)
                {
                    player.Out.SendMessage("All demonic minions have been slain! Morgana is departing. The tower can now be cleansed.", 
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                }
                else
                {
                    // Give progress feedback
                    int totalKilled = Morgana.BechardDemonicMinionsCount + Morgana.SilchardeDemonicMinionsCount;
                    player.Out.SendMessage($"Demonic minion slain! Keep fighting until all are defeated. ({totalKilled}/20)", 
                                          eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            base.OnKillMob(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "demonic minion" && target is GameNPC;
        }
    }

    public class Step_PerformRitualAtTower : BlackthornQuestStep
    {
        private int clearMessages = 0;
        private const int REQUIRED_CLEAR_MESSAGES = 5;
        private bool ritualStarted = false;
        private ECSGameTimer ritualTimer;
        private static TowerRitualArea towerArea;
        private const int TOWER_RITUAL_RADIUS = 500; // 500 units radius

        public Step_PerformRitualAtTower(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
            
            // Create the tower area if it doesn't exist
            if (towerArea == null)
            {
                CreateTowerArea();
            }
        }

        public override string Description
        {
            get
            {
                if (clearMessages > 0)
                    return $"Stand at the fallen tower to cleanse it of necromantic ties ({clearMessages}/{REQUIRED_CLEAR_MESSAGES}).";
                else
                    return "Travel to the fallen tower in Lyonesse and enter the ritual area to begin the cleansing.";
            }
        }

        private static void CreateTowerArea()
        {
            if (towerArea != null && towerArea.ObjectState == GameObject.eObjectState.Active)
                return;

            towerArea = new TowerRitualArea();
            towerArea.Name = "Tower Ritual Area";
            towerArea.CurrentRegionID = 1; // Albion mainland
            // Tower coordinates from MorganaBechardSilcharde.cs
            towerArea.X = 306044;
            towerArea.Y = 670253;
            towerArea.Z = 3028;
            towerArea.Heading = 0;
            towerArea.AddToWorld();
        }

        public override void OnStayInsideArea(NPCArea args)
        {
            if (args is TowerRitualArea && Player != null && !ritualStarted)
            {
                var dagger = Player.Inventory.GetFirstItemByID("quest_jeweled_ritual_dagger", 
                    eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                
                if (dagger != null)
                {
                    ritualStarted = true;
                    Player.Out.SendMessage("You have entered the tower's ritual area. The jeweled dagger begins to glow with ancient power!", 
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    StartRitualSequence();
                }
                else
                {
                    Player.Out.SendMessage("You sense powerful energies at the tower, but you need the jeweled ritual dagger to harness them.", 
                                          eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            
            base.OnStayInsideArea(args);
        }

        private void StartRitualSequence()
        {
            if (Player == null) return;
            
            Player.Out.SendMessage("The ritual has begun! Stand still while the tower is cleansed...", 
                                  eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            
            // Start a timer that repeatedly shows the cleansing message
            ritualTimer = new ECSGameTimer(Player);
            ritualTimer.Callback = new ECSGameTimer.ECSTimerCallback(RitualTick);
            ritualTimer.Start(3000); // Every 3 seconds
        }

        private int RitualTick(ECSGameTimer timer)
        {
            if (Player == null)
            {
                ritualStarted = false;
                clearMessages = 0;
                return 0; // Stop timer
            }

            // Check if player still has the dagger
            var dagger = Player.Inventory.GetFirstItemByID("quest_jeweled_ritual_dagger", 
                eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (dagger == null)
            {
                Player.Out.SendMessage("The ritual has been interrupted! The dagger is missing.", 
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                ritualStarted = false;
                clearMessages = 0;
                return 0;
            }

            // Check if player is still in the area
            bool isInArea = false;
            if (towerArea != null && towerArea.ObjectState == GameObject.eObjectState.Active)
            {
                isInArea = Player.IsWithinRadius(towerArea, TOWER_RITUAL_RADIUS);
            }

            if (!isInArea)
            {
                Player.Out.SendMessage("You have left the tower area! The ritual has been interrupted.", 
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                ritualStarted = false;
                clearMessages = 0;
                return 0;
            }

            clearMessages++;
            Player.Out.SendMessage("You sense the tower is clear of necromantic ties!", 
                                  eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (clearMessages >= REQUIRED_CLEAR_MESSAGES)
            {
                CompleteCleansing();
                return 0;
            }

            return 3000; // Continue timer, tick again in 3 seconds
        }

        private void CompleteCleansing()
        {
            var player = this.Player;
            if (player == null) return;

            var dagger = player.Inventory.GetFirstItemByID("quest_jeweled_ritual_dagger", 
                eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (dagger != null)
            {
                player.Inventory.RemoveItem(dagger);
                player.Out.SendMessage("The jeweled ritual dagger dissolves into pure light as the ritual completes!", 
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            player.Out.SendMessage("A sense of calm settles about you!", 
                                  eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("The tower has been cleansed of Morgana's influence. Return to Master Ferowl in Cotswold to report your success.", 
                                  eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            ritualStarted = false;
            clearMessages = 0;
            this.Quest.AdvanceQuestStep();
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return false;
        }
    }

    /// <summary>
    /// Special NPCArea for the tower ritual in Lyonesse
    /// </summary>
    public class TowerRitualArea : NPCArea
    {
        private const int AREA_RADIUS = 500; // Area detection radius

        public TowerRitualArea() : base()
        {
        }

        public override bool AddToWorld()
        {
            // Make sure only one instance exists
            foreach (GameNPC npc in GetNPCsInRadius(5000))
            {
                if (npc.Brain is TowerRitualAreaBrain)
                    return false;
            }

            Model = 1; // Invisible
            Name = "Tower Ritual Area";
            GuildName = "";
            Flags = eFlags.DONTSHOWNAME | eFlags.CANTTARGET | eFlags.PEACE;
            
            TowerRitualAreaBrain brain = new TowerRitualAreaBrain();
            SetOwnBrain(brain);
            
            return base.AddToWorld();
        }

        public override bool IsVisibleTo(GameObject checkObject)
        {
            // Area should be invisible to all players
            return false;
        }

        public override bool CanEnterArea(BTPlayer player)
        {
            if (player == null) return false;

            // Check if player is within radius
            if (!player.IsWithinRadius(this, AREA_RADIUS))
                return false;

            // Only allow entry if player is on the correct quest step
            var quest = player.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBrokenIV)) as Quest_TW_SymbolOfTheBrokenIV;
            if (quest == null) return false;

            // Check if player is on Step_PerformRitualAtTower
            return quest.CurrentGoal is Step_PerformRitualAtTower;
        }

        public override void OnEnterArea(BTPlayer player)
        {
            if (player == null) return;

            var quest = player.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBrokenIV)) as Quest_TW_SymbolOfTheBrokenIV;
            if (quest == null) return;

            if (quest.CurrentGoal is Step_PerformRitualAtTower ritualStep)
            {
                // Trigger the ritual through the quest step's OnStayInsideArea
                ritualStep.OnStayInsideArea(this);
            }

            base.OnEnterArea(player);
        }

        public override void OnLeaveArea(BTPlayer player)
        {
            if (player == null) return;

            var quest = player.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBrokenIV)) as Quest_TW_SymbolOfTheBrokenIV;
            if (quest == null) return;

            if (quest.CurrentGoal is Step_PerformRitualAtTower)
            {
                player.Out.SendMessage("You have left the tower's ritual area.", 
                                      eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            base.OnLeaveArea(player);
        }
    }
}

public class Step_ReturnToMasterFerowl : BlackthornQuestStep
{
    public Step_ReturnToMasterFerowl(BTPlayer player, BlackthornQuest quest) : base(player, quest)
    {
        Target = 1;
    }

    public override string Description
    {
        get
        {
            return "Return to Master Ferowl in Cotswold to report the tower's cleansing and complete your epic journey.";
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
            npc.SayTo(wArgs, $"Ah, {wArgs.Name}! Word has reached me of your [triumph] at the fallen tower in Lyonesse. Tell me of it!");
        }
    }

    public override void OnWhisperWithNPC(WhisperEventArgs args)
    {
        var wArgs = args.Source as BTPlayer;
        if (wArgs == null) return;

        if (args.Target is not GameNPC npc)
            return;

        var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBrokenIV)) as Quest_TW_SymbolOfTheBrokenIV;
        if (currentQuest == null || currentQuest.CurrentGoal != this)
            return;

        if (npc.Name == "Master Ferowl")
        {
            switch (args.Text)
            {
                case "triumph":
                    npc.SayTo(wArgs, $"You cleansed the tower! This is magnificent news. Morgana's hold on that place has been broken. " +
                                     $"The ritual dagger served its [purpose] well.");
                    break;
                case "purpose":
                    npc.SayTo(wArgs, $"Indeed. The dagger was forged from the essence of the drake's heart and the King's Wight's skull. " +
                                     $"It held just enough power to sever the necromantic ties binding that tower. " +
                                     $"You faced Bechard, Silcharde, and witnessed Morgana's power firsthand, yet you prevailed. " +
                                     $"Your training is now [complete].");
                    break;
                case "complete":
                    npc.SayTo(wArgs, $"You have proven yourself time and again, {wArgs.Name}. From the Hidden Eye to the cleansing of the tower, " +
                                     $"from facing the undead legions to standing against Morgana's demonic guardians, " +
                                     $"you have faced every challenge with courage and skill. " +
                                     $"The realm of Albion is fortunate to have a champion such as you. " +
                                     $"Your epic [journey] has come to an end.");
                    break;
                case "journey":
                    npc.SayTo(wArgs, $"Go forth, {wArgs.Name}, and let all of Albion know that you stand ready to defend our realm against any threat, " +
                                     $"be it mortal or from the darkest depths of Morgana's power! " +
                                     $"You have earned your place among the greatest champions of our age. May the light guide you always!");

                    wArgs.Out.SendMessage("You have completed the Symbol of the Broken IV quest!",
                                         eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    wArgs.Out.SendMessage("You are now a true champion of Albion!",
                                         eChatType.CT_Important, eChatLoc.CL_SystemWindow);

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


namespace DOL.AI.Brain
{
    public class TowerRitualAreaBrain : StandardMobBrain
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public TowerRitualAreaBrain() : base()
        {
            AggroLevel = 0;
            AggroRange = 0;
            ThinkInterval = 1500;
        }

        public override void Think()
        {
            // This area doesn't need to think or do anything
            // It just serves as a trigger zone
            base.Think();
        }
    }
}