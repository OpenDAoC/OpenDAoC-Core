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
    [QuestStep(typeof(Step_SpeakWithVismerForComponents), Order = 1)]
    [QuestStep(typeof(Step_SlayFavius), Order = 2)]
    [QuestStep(typeof(Step_GoToSummoningCircle), Order = 3)]
    [QuestStep(typeof(Step_SummonAndSlayKnight), Order = 4)]
    [QuestStep(typeof(Step_ReturnToVismerFinal), Order = 5)]
    public class Quest_TW_AnimareIIMorti : BlackthornQuest
    {
        private static SummoningCircleSalisbury summoningCircle = null;

        //Traveler's Way -- Animare II Morti
        public Quest_TW_AnimareIIMorti(DBRewardQuest dataQuest)
            : base(dataQuest)
        {

        }
        public Quest_TW_AnimareIIMorti(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {

        }

        [ScriptLoadedEvent]
        public static void CreateSummoningCircle(DOLEvent e, object sender, EventArgs args)
        {
            // Create the summoning circle area north of the fallen tower
            summoningCircle = new SummoningCircleSalisbury();
            summoningCircle.AddToWorld();
        }

        [ScriptUnloadedEvent]
        public static void RemoveSummoningCircle(DOLEvent e, object sender, EventArgs args)
        {
            // Clean up the summoning circle when script unloads
            if (summoningCircle != null)
            {
                summoningCircle.RemoveFromWorld();
                summoningCircle = null;
            }
        }

        public override string Story
        {
            get
            {
                return $"Master Vismer of Camelot speaks of the continued pursuit to control the raising of the undead. " +
                       $"He provides you with sacred summoning spell components and sends you to slay Favius, a Roman Guard near the Fallen Tower in Salisbury Plains. " +
                       $"With Favius defeated, you travel north to the ancient summoning circle and speak the words of power: 'abeo decido animus exspecto terra' under the cover of night. " +
                       $"The ritual summons a fearsome Roman Burning Knight, and with this deed done, you return to Master Vismer with proof of your growing mastery over death itself.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Master Vismer has given you summoning spell components and tasks you with slaying Favius near the Fallen Tower. Then perform the summoning ritual at night in the circle north of the tower, defeat the Roman Burning Knight, and return to Vismer.";
            }
        }

        // This method is called when the quest is being offered
        public override bool CanObjectStartQuest(GameObject obj)
        {
            // Camelot City
            return obj.CurrentRegionID == 10 && obj is GameNPC && obj.Name == "Master Vismer";
        }

        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            if (!base.CheckQuestQualification(giver, player)) return false;

            bool hasCompletedLaMortiParla = false;
            foreach (AbstractQuest q in player.GetFinishedQuests())
            {
                if (q.Name == "La Morti Parla (Epic 4)" || (q is DQRewardQ dq && dq.ID == 8006))
                {
                    hasCompletedLaMortiParla = true;
                    break;
                }
            }

            if (!hasCompletedLaMortiParla)
                return false;

            return giver.Name == "Master Vismer" && giver is GameNPC;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc.Name == "Master Vismer" && npc is GameNPC;
        }

        public override void AbortQuest()
        {
            base.AbortQuest();
            var item = m_questPlayer.Inventory.GetFirstItemByID("quest_summoning_spell_components", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (item != null)
            {
                m_questPlayer.Inventory.RemoveItem(item);
                m_questPlayer.Out.SendMessage($"The Summoning Spell Components have been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }
    }

    /// <summary>
    /// Custom NPCArea for the summoning circle north of the fallen tower in Salisbury Plains
    /// </summary>
    public class SummoningCircleSalisbury : NPCArea
    {
        private const int SALISBURY_REGION = 239;

        public SummoningCircleSalisbury()
        {
            this.Name = "Ancient Summoning Circle";
            this.GuildName = "Circle of Power";
            this.Model = 1; // Invisible model
            this.Size = 1;
            this.Level = 50;
            this.Realm = eRealm.None;

            // Set location north of the fallen tower in Salisbury Plains
            // Coordinates approximate - adjust based on actual game terrain
            this.X = 603470;
            this.Y = 593329;
            this.Z = 2535;
            this.Heading = 0;
            this.CurrentRegionID = SALISBURY_REGION;
        }

        public override bool AddToWorld()
        {
            bool added = base.AddToWorld();
            if (added)
            {
                // Set up the NPCAreaBrain with appropriate range
                if (Brain is NPCAreaBrain areaBrain)
                {
                    areaBrain.AggroRange = 1000;
                }
                else
                {
                    NPCAreaBrain brain = new NPCAreaBrain();
                    brain.AggroRange = 1000;
                    SetOwnBrain(brain);
                }
            }
            return added;
        }

        public override bool IsVisibleTo(GameObject checkObject)
        {
            // Only visible to GMs for debugging
            if (checkObject is GamePlayer player)
            {
                return player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM;
            }
            return false;
        }

        public override bool CanEnterArea(BTPlayer player)
        {
            var quest = player.IsDoingQuest(typeof(Quest_TW_AnimareIIMorti)) as Quest_TW_AnimareIIMorti;
            if (quest != null)
            {
                // Check if we're on the GoToSummoningCircle step or beyond
                var summonStep = quest.Goals.FirstOrDefault(g => g is Step_GoToSummoningCircle);
                if (summonStep != null && quest.CurrentGoal != null)
                {
                    return quest.CurrentGoal.GoalIndex >= summonStep.GoalIndex;
                }
            }
            return false;
        }

        public override void OnEnterArea(BTPlayer player)
        {
            base.OnEnterArea(player);
            player.Out.SendMessage("You feel the ancient power of this summoning circle resonating around you.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public override void OnLeaveArea(BTPlayer player)
        {
            base.OnLeaveArea(player);
            player.Out.SendMessage("The mystical energies of the circle fade as you step away.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }

    public class Step_SpeakWithVismerForComponents : BlackthornQuestStep
    {
        public Step_SpeakWithVismerForComponents(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Speak with Master Vismer at the Academy in Camelot City.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;
            
            DbInventoryItem item = wArgs.Inventory.GetFirstItemByID("quest_summoning_spell_components", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (npc.Name == "Master Vismer")
            {
                if (item != null)
                {
                    npc.SayTo(wArgs, $"These Summoning Spell Components hold the power to call forth the ancient dead. " +
                                     $"But first, you must prove your worth by slaying [Favius], a Roman Guard who lingers " +
                                     $"near the Fallen Tower in Salisbury Plains.");
                }
                else
                {
                    npc.SayTo(wArgs, $"Good day, {wArgs.Name}. Your mastery of La Morti Parla was impressive, but the path of necromancy " +
                                     $"demands ever greater control over the undead. The time has come for the next [trial].");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_AnimareIIMorti)) as Quest_TW_AnimareIIMorti;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc.Name == "Master Vismer")
            {
                switch (args.Text)
                {
                    case "trial":
                        npc.SayTo(wArgs, $"Indeed. You must now learn to command the ancient dead, to bind them to your will " +
                                         $"through ritual and force. Take these [components], they are sacred and powerful.");
                        break;

                    case "components":
                        var player = this.Player;
                        if (player == null)
                            return;

                        DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_summoning_spell_components");
                        if (itemTemplate != null)
                        {
                            GameInventoryItem item = GameInventoryItem.Create(itemTemplate);
                            var existingItem = player.Inventory.GetFirstItemByID("quest_summoning_spell_components", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                            if (existingItem == null)
                            {
                                if (player.ReceiveItem(npc, item))
                                {
                                    npc.SayTo(wArgs, $"These Summoning Spell Components hold the power to call forth the ancient dead. " +
                                                     $"But first, you must prove your worth by slaying [Favius], a Roman Guard who lingers " +
                                                     $"near the Fallen Tower in Salisbury Plains.");
                                }
                                else
                                {
                                    npc.SayTo(wArgs, $"Your bags seem quite full, {wArgs.Name}. Make some space and I'll give you the components.");
                                }
                            }
                            else
                            {
                                npc.SayTo(wArgs, $"You already have the components.");
                            }
                        }
                        break;

                    case "Favius":
                        var components = wArgs.Inventory.GetFirstItemByID("quest_summoning_spell_components", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (components != null)
                        {
                            npc.SayTo(wArgs, $"Favius is a stubborn spirit, bound to guard the ruins near the Fallen Tower. " +
                                             $"He must be defeated before you can proceed with the greater summoning. " +
                                             $"Once he falls, seek the ancient circle north of the tower. There, under cover of night, " +
                                             $"you will speak the words of [power] to call forth something far more dangerous.");         
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"You must first receive the summoning components. Speak of [components] again.");
                        }
                        break;

                    case "power":
                        npc.SayTo(wArgs, $"The ancient words are 'abeo decido animus exspecto terra'. Remember them well, " +
                                         $"for they will summon a Roman Burning Knight, a creature of flame and fury. " +
                                         $"Defeat both Favius and the burning knight, then return to me with proof of your victory.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_summoning_spell_components")
            {
                Player.Out.SendMessage("You have received the Summoning Spell Components.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            base.OnGiveItemToPlayer(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Vismer" && target is GameNPC;
        }
    }

    public class Step_SlayFavius : BlackthornQuestStep
    {
        public Step_SlayFavius(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Travel to Salisbury Plains and slay Favius near the Fallen Tower.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Vismer")
            {
                npc.SayTo(wArgs, $"Favius guards the ruins near the Fallen Tower in Salisbury Plains. " +
                                 $"You must defeat him before proceeding to the summoning circle. " +
                                 $"Be warned, he is no ordinary spirit, but a guardian bound by ancient oaths.");
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (args.Target.Name.ToLower().Contains("centurion favius"))
            {
                var player = this.Player;
                if (player != null)
                {
                    args?.Target.Say("You won't defeat me, mortal! The ancient circle awaits you!");
                    this.Quest.AdvanceQuestStep();
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Vismer" && target is GameNPC;
        }
    }

    public class Step_GoToSummoningCircle : BlackthornQuestStep
    {
        public Step_GoToSummoningCircle(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Find the summoning circle north of the Fallen Tower in Salisbury Plains.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.EnterNPCArea && eventArgs is EnterNPCAreaEventArgs args)
            {
                // Check if it's the summoning circle
                if (args.Area.Name == "Ancient Summoning Circle")
                {
                    Player.Out.SendMessage("You have found the ancient summoning circle. Wait for nightfall to perform the ritual.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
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

            if (npc.Name == "Master Vismer")
            {
                npc.SayTo(wArgs, $"You must find the ancient summoning circle north of the Fallen Tower. " +
                                 $"There, under the cover of night, you will speak the words of power to summon the burning knight.");
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Vismer" && target is GameNPC;
        }
    }

    public class Step_SummonAndSlayKnight : BlackthornQuestStep
    {
        private bool summoningCompleted = false;
        private GameNPC summonedKnight = null;
        private bool playerInSummoningArea = false;
        private bool knightDefeated = false;

        public Step_SummonAndSlayKnight(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Speak 'abeo decido animus exspecto terra' to summon and defeat the Roman Burning Knight.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.EnterNPCArea && eventArgs is EnterNPCAreaEventArgs args)
            {
                if (args.Area.Name == "Ancient Summoning Circle")
                {
                    playerInSummoningArea = true;
                }
            }
            else if (action == EPlayerAction.LeaveNPCArea && eventArgs is LeaveNPCAreaEventArgs leaveArgs)
            {
                if (leaveArgs.Area.Name == "Ancient Summoning Circle")
                {
                    playerInSummoningArea = false;
                }
            }

            base.OnDoAction(action, eventArgs);
        }

        public override void OnSay(SayEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (!playerInSummoningArea)
            {
                wArgs.Out.SendMessage("You must be within the ancient summoning circle to perform this ritual.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (args.Text.ToLower().Trim() == "abeo decido animus exspecto terra")
            {
                var components = wArgs.Inventory.GetFirstItemByID("quest_summoning_spell_components", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (components == null)
                {
                    wArgs.Out.SendMessage("You need the Summoning Spell Components to perform this ritual.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (!IsNightTime(wArgs))
                {
                    wArgs.Out.SendMessage("The ritual can only be performed under the cover of darkness. Wait for nightfall.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Check if the quest is actually completed (knight defeated)
                if (knightDefeated)
                {
                    wArgs.Out.SendMessage("The ritual has already been completed successfully.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Check if there's already a knight summoned and alive
                if (summonedKnight != null && summonedKnight.IsAlive)
                {
                    wArgs.Out.SendMessage("The Roman Burning Knight still walks this realm. Defeat it before attempting to summon another.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Allow summoning if no knight exists or if the previous one was dismissed
                SummonKnight(wArgs, components);
            }

            base.OnSay(args);
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (args.Target.Name.ToLower().Contains("roman burning knight"))
            {
                var player = this.Player;
                if (player != null)
                {
                    // Verify this is actually our summoned knight
                    if (summonedKnight != null && args.Target == summonedKnight)
                    {
                        args?.Target.Say("The Roman Empire will not be destroyed! We will prevail!");
                        knightDefeated = true;
                        summonedKnight = null;
                        
                        // Remove the summoning components only when the knight is defeated
                        var components = player.Inventory.GetFirstItemByID("quest_summoning_spell_components", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (components != null)
                        {
                            player.Inventory.RemoveItem(components);
                            player.Out.SendMessage("The Summoning Spell Components dissolve in a burst of dark energy, their purpose fulfilled!", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
                        }
                        
                        player.Out.SendMessage("The Roman Burning Knight has been defeated! Return to Master Vismer with news of your victory.", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                        this.Quest.AdvanceQuestStep();
                    }
                    else
                    {
                        player.Out.SendMessage("You must defeat the Roman Burning Knight that you summoned.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }
            }
        }

        private bool IsNightTime(BTPlayer player)
        {
            return player.CurrentRegion.IsNightTime;
        }

        private void SummonKnight(BTPlayer player, DbInventoryItem components)
        {
            // Create dramatic effect messages
            player.Out.SendMessage("The ancient words echo through the night air.", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("Dark energies swirl around the summoning circle!", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            // Summon the Roman Burning Knight
            summonedKnight = new GameNPC();
            summonedKnight.Name = "Roman Burning Knight";
            summonedKnight.Model = 109;
            summonedKnight.Size = 60;
            summonedKnight.Level = 30;
            summonedKnight.Realm = eRealm.None;
            summonedKnight.CurrentRegionID = player.CurrentRegionID;

            summonedKnight.X = player.X + Util.Random(-200, 200);
            summonedKnight.Y = player.Y + Util.Random(-200, 200);
            summonedKnight.Z = player.Z;
            summonedKnight.Heading = (ushort)Util.Random(0, 4096);

            // Make the knight aggressive
            StandardMobBrain brain = new StandardMobBrain();
            brain.AggroLevel = 90;
            brain.AggroRange = 1000;       
            summonedKnight.AddBrain(brain);
            summonedKnight.MaxHealth = 2000;
            summonedKnight.Health = summonedKnight.MaxHealth;
            summonedKnight.AddToWorld();

            // Notify all nearby players
            foreach (GamePlayer nearbyPlayer in summonedKnight.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                nearbyPlayer.Out.SendMessage("A Roman Burning Knight materializes from the flames of the underworld!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            }

            summonedKnight.Say("By fire and fury, I am bound to this realm! Who dares disturb my eternal rest?");

            // Start a 3-minute timer to check if the knight should be dismissed
            new ECSGameTimer(summonedKnight, new ECSGameTimer.ECSTimerCallback(DismissKnight), 180000);

        }

        private int DismissKnight(ECSGameTimer timer)
        {
            if (summonedKnight != null)
            {
                if (summonedKnight.InCombat)
                { 
                    return 30000; // Check again in 30 seconds if still in combat
                }
                else
                {
                    summonedKnight.Say("My flames fade... I return to the underworld!");
                    summonedKnight.RemoveFromWorld();
                    summonedKnight = null;
                }
            }
            return 0;
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Vismer")
            {
                if (!summoningCompleted)
                {
                    npc.SayTo(wArgs, $"You must wait for nightfall and speak the words 'abeo decido animus exspecto terra' " +
                                     $"within the summoning circle. The components will call forth a Roman Burning Knight. " +
                                     $"Defeat it to prove your mastery over the undead.");
                }
                else if (!knightDefeated)
                {
                    if (summonedKnight != null && summonedKnight.IsAlive)
                    {
                        npc.SayTo(wArgs, $"The Roman Burning Knight awaits your challenge. Only by defeating this creature of flame " +
                                         $"can you prove your mastery over the most dangerous of summoned undead.");
                    }
                    else
                    {
                        npc.SayTo(wArgs, $"You must wait for nightfall and speak the words 'abeo decido animus exspecto terra' " +
                                     $"within the summoning circle. The components will call forth a Roman Burning Knight. " +
                                     $"Defeat it to prove your mastery over the undead.");
                    }
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return (target.Name == "Master Vismer" || target.Name == "Roman Burning Knight") && target is GameNPC;
        }
    }

    public class Step_ReturnToVismerFinal : BlackthornQuestStep
    {
        public Step_ReturnToVismerFinal(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Return to Master Vismer at the Academy in Camelot City.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Vismer")
            {
                npc.SayTo(wArgs, $"I sense the echoes of your victory, {wArgs.Name}. The summoning circle has felt your power, " +
                                 $"and both Favius and the Roman Burning Knight have fallen before you. " +
                                 $"Tell me of your [triumph].");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_AnimareIIMorti)) as Quest_TW_AnimareIIMorti;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
            {
                // Player is not on this step, ignore whispers
                return;
            }

            if (npc.Name == "Master Vismer")
            {
                switch (args.Text)
                {
                    case "triumph":
                        npc.SayTo(wArgs, $"Perfect! You have proven that you can not only summon the ancient dead, " +
                                        $"but also command and destroy them when necessary. This is a crucial skill for any " +
                                        $"true necromancer. Your mastery over death itself grows [stronger].");             
                        break;

                    case "stronger":
                        npc.SayTo(wArgs, $"Indeed. The path of necromancy is fraught with danger, not just from the living " +
                                        $"who fear us, but from the very forces we seek to control. You have shown wisdom " +
                                        $"in both summoning and banishing. Your journey into the darker arts continues, " +
                                        $"and I sense greater trials await you. For now, rest and prepare. The shadows have " +
                                        $"much more to teach you.");
                        this.Quest.AdvanceQuestStep(); 
                        break;
                }
            }
        }
    }
}