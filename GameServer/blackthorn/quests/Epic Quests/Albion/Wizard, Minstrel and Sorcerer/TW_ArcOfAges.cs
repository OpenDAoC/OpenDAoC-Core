using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerClass;
using DOL.GS.Quests;
using DOL.GS.Trainer;
using Blackthorn.GS.QuestDirector;
using log4net;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Timers;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_SpeakWithTrainer), Order = 1)]
    [QuestStep(typeof(Step_SpeakWithVismer_Arc), Order = 2)]
    [QuestStep(typeof(Step_FindLethantisTower), Order = 3)]
    [QuestStep(typeof(Step_TeleportToSnowdonia), Order = 4)]
    [QuestStep(typeof(Step_SpeakWithNimue), Order = 5)]
    [QuestStep(typeof(Step_KillForgottenEmperor), Order = 6)]
    [QuestStep(typeof(Step_WieldStaffOfEnlightenment), Order = 7)]
    [QuestStep(typeof(Step_UseLethantisNorthPlatform), Order = 8)]
    [QuestStep(typeof(Step_TravelToForestSauvage), Order = 9)]
    [QuestStep(typeof(Step_FindArcOfAges), Order = 10)]
    [QuestStep(typeof(Step_ReturnTomeToVismer), Order = 11)]
    public class Quest_TW_ArcOfAges : BlackthornQuest
    {
        // Removed class-specific platforms - now there's just one East and one North platform for all classes
        private static LethantisPlatformArea eastPlatform = null;
        private static LethantisPlatformArea northPlatform = null;
        
        private static ArcOfAgesArea arcOfAgesArea = null;
        private static ForestSauvagePlatformArea forestSauvagePlatform = null;

        // Static dictionary to track Lady Nimue instances per quest member
        private static Dictionary<string, LadyNimue> questNimues = new Dictionary<string, LadyNimue>();

        // TW - Arc of Ages

public Quest_TW_ArcOfAges(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, RewardQuestTemplate baseQuest) : base(questingPlayer, charQuest, baseQuest) { }

        [ScriptLoadedEvent]
        public static void CreateSpecialAreas(DOLEvent e, object sender, EventArgs args)
        {
            // East Platform
            eastPlatform = new LethantisPlatformArea("East", 239, 498809, 587719, 2484);
            eastPlatform.AddToWorld();

            // North Platform
            northPlatform = new LethantisPlatformArea("North", 239, 497457, 586384, 2484);
            northPlatform.AddToWorld();

            arcOfAgesArea = new ArcOfAgesArea();
            arcOfAgesArea.AddToWorld();

            forestSauvagePlatform = new ForestSauvagePlatformArea();
            forestSauvagePlatform.AddToWorld();
        }

        [ScriptUnloadedEvent]
        public static void RemoveSpecialAreas(DOLEvent e, object sender, EventArgs args)
        {
            eastPlatform?.RemoveFromWorld();
            eastPlatform = null;
            northPlatform?.RemoveFromWorld();
            northPlatform = null;
            
            arcOfAgesArea?.RemoveFromWorld();
            arcOfAgesArea = null;
            forestSauvagePlatform?.RemoveFromWorld();
            forestSauvagePlatform = null;

            // Clean up any Lady Nimue instances
            foreach (var nimue in questNimues.Values)
            {
                nimue.RemoveFromWorld();
            }
            questNimues.Clear();
        }

        public static void SpawnLadyNimueForPlayer(BTPlayer player)
        {
            if (questNimues.ContainsKey(player.Name))
            {
                // Lady Nimue already exists for this player
                return;
            }

            LadyNimue nimue = new LadyNimue(player.Name);
            nimue.X = 531334;
            nimue.Y = 335865;
            nimue.Z = 7217;
            nimue.Heading = 4094;
            nimue.CurrentRegionID = 239; // Snowdonia
            nimue.AddToWorld();

            questNimues[player.Name] = nimue;
        }

        public static void RemoveLadyNimueForPlayer(string playerName)
        {
            if (questNimues.ContainsKey(playerName))
            {
                var nimue = questNimues[playerName];

                ECSGameTimer removeTimer = new ECSGameTimer(nimue);
                removeTimer.Callback = (timer) =>
                {
                    nimue.RemoveFromWorld();
                    questNimues.Remove(playerName);
                    return 0;
                };
                removeTimer.Start(2000);
            }
        }

        public override string Story
        {
            get
            {
                return "Your trainer speaks of Master Vismer's urgent need for your skills once more. A path of ancient " +
                       "mysteries awaits, beginning with a mysterious scroll that will lead you to the secretive Lethantis " +
                       "Association. From there, your journey will take you across the realm to uncover powerful artifacts: " +
                       "the Staff of Enlightenment from a forgotten emperor's tomb, and the legendary Arc of Ages guarded " +
                       "by undead Roman Centurions. Each step reveals deeper secrets of the Academy's ancient wisdom, " +
                       "culminating in the acquisition of knowledge that few have ever possessed.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Your trainer has directed you to Master Vismer, who needs your assistance once again. Follow the " +
                       "path from the Lethantis Association to Lady Nimue, retrieve the Staff of Enlightenment from the " +
                       "Forgotten Emperor in Cornwall, and ultimately claim the Arc of Ages in Hadrian's Wall to complete " +
                       "this ancient trial of wisdom.";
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

            bool hasCompletedLegionePerso = false;
            foreach (AbstractQuest q in player.GetFinishedQuests())
            {
                if (q.Name == "Legione Perso (Epic 6)" || (q is PlayerRewardQuestProgress dq && dq.ID == 8008))
                {
                    hasCompletedLegionePerso = true;
                    break;
                }
            }

            if (!hasCompletedLegionePerso)
                return false;

            return giver is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc.Name == "Master Vismer" && npc is GameNPC;
        }

        public override void AbortQuest()
        {
            base.AbortQuest();
            var scroll = m_questPlayer.Inventory.GetFirstItemByID("quest_vismer_scroll", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (scroll != null)
            {
                m_questPlayer.Inventory.RemoveItem(scroll);
                m_questPlayer.Out.SendMessage("The Vismer Scroll has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            var staff = m_questPlayer.Inventory.GetFirstItemByID("quest_staff_of_enlightenment", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (staff != null)
            {
                m_questPlayer.Inventory.RemoveItem(staff);
                m_questPlayer.Out.SendMessage("The Staff of Enlightenment has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            var tome = m_questPlayer.Inventory.GetFirstItemByID("quest_tome_of_summoning", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (tome != null)
            {
                m_questPlayer.Inventory.RemoveItem(tome);
                m_questPlayer.Out.SendMessage("The Tome of Summoning has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            // Clean up Lady Nimue for this player
            if (m_questPlayer is BTPlayer btPlayer)
            {
                RemoveLadyNimueForPlayer(btPlayer.Name);
            }
        }
    }

    /// <summary>
    /// Lady Nimue - Quest-specific NPC that only appears to players doing the Arc of Ages quest
    /// </summary>
    public class LadyNimue : GameNPC
    {
        private string questPlayerName;

        public LadyNimue(string playerName) : base(new StandardMobBrain())
        {
            questPlayerName = playerName;
            
            Name = "Lady Nimue";
            GuildName = "Lady of the Lake";
            Model = 7; // Female high elf model
            Size = 55;
            Level = 95;
            Realm = eRealm.Albion;
            Flags = eFlags.PEACE;
            
            Strength = 100;
            Constitution = 100;
            Dexterity = 100;
            Quickness = 100;
            Intelligence = 200;
            Piety = 200;
            Empathy = 200;
            Charisma = 200;

            MaxSpeedBase = 0;
        }

        /// <summary>
        /// Only visible to the specific quest player
        /// </summary>
        public override bool IsVisibleTo(GameObject checkObject)
        {
            if (checkObject is GamePlayer player)
            {
                // Always visible to GMs
                if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
                    return true;

                // Only visible to the player this Nimue was spawned for, and only if they're on the quest
                if (player.Name == questPlayerName)
                {
                    var quest = player.IsDoingQuest(typeof(Quest_TW_ArcOfAges)) as Quest_TW_ArcOfAges;
                    return quest != null && (quest.CurrentGoal is Step_SpeakWithNimue || 
                                           quest.CurrentGoal is Step_TeleportToSnowdonia);
                }
            }

            return false;
        }

        public override bool Interact(GamePlayer player)
        {
            if (!IsVisibleTo(player))
                return false;

            if (player.Name != questPlayerName)
            {
                // This should not happen due to IsVisibleTo, but safety check
                return false;
            }

            return base.Interact(player);
        }
    }

    /// <summary>
    /// Custom NPCArea for the Lethantis Platform teleportation
    /// </summary>
    public class LethantisPlatformArea : NPCArea
    {
        private readonly string platformType;
        public LethantisPlatformArea(string type, int regionId, int x, int y, int z)
            : base(new NPCAreaBrain { AggroRange = 300 })
        {
            platformType = type;
            
            this.Name = $"Lethantis {type} Platform";
            this.GuildName = "Lethantis Association";
            this.Model = 1; // Invisible model
            this.Size = 1;
            this.Level = 50;
            this.Realm = eRealm.None;
            this.Flags = GameNPC.eFlags.PEACE | GameNPC.eFlags.INVISIBLETOPLAYERS;

            this.X = x;
            this.Y = y;
            this.Z = z;
            this.Heading = 2048;
            this.CurrentRegionID = (ushort)regionId;
        }

        public override bool AddToWorld()
        {
            if (Brain is NPCAreaBrain areaBrain)
                areaBrain.AggroRange = 300; // Set aggro range to match size

            return base.AddToWorld();
        }

        public override bool IsVisibleTo(GameObject checkObject)
        {
            if (checkObject is GamePlayer player)
            {
                return player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM;
            }
            return false;
        }

        public override bool CanEnterArea(BTPlayer player)
        {
            // Removed class restriction check - now available to all classes
            if (QuestDirectorNpcBehaviorService.IsTrackingArea(player, DisplayMessage))
                return true;

            var quest = player.IsDoingQuest(typeof(Quest_TW_ArcOfAges)) as Quest_TW_ArcOfAges;
            if (quest != null)
            {
                if (platformType == "East")
                {
                    return quest.CurrentGoal is Step_FindLethantisTower || quest.CurrentGoal is Step_TeleportToSnowdonia;
                }
                else // North
                {
                    return quest.CurrentGoal is Step_UseLethantisNorthPlatform;
                }
            }
            return false;
        }

        public override void OnEnterArea(BTPlayer player)
        {
            base.OnEnterArea(player);
            
            var quest = player.IsDoingQuest(typeof(Quest_TW_ArcOfAges)) as Quest_TW_ArcOfAges;
            if (quest == null) return;

            if (platformType == "East" && quest.CurrentGoal is Step_FindLethantisTower)
            {
                player.Out.SendMessage("You have found the Lethantis Tower. The eastern platform hums with magical energy.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                quest.AdvanceQuestStep();
            }
            else if (platformType == "East" && quest.CurrentGoal is Step_TeleportToSnowdonia)
            {
                player.Out.SendMessage("You step onto the platform and are engulfed in a brilliant flash of light!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                
                // Teleport to Snowdonia near Lady Nimue and spawn her
                player.MoveTo(239, 531340, 336452, 7120, 2021);

                // Spawn Lady Nimue for this specific player
                Quest_TW_ArcOfAges.SpawnLadyNimueForPlayer(player);
                
                quest.AdvanceQuestStep();
            }
            else if (platformType == "North" && quest.CurrentGoal is Step_UseLethantisNorthPlatform)
            {
                var staff = player.Inventory.GetFirstItemByID("quest_staff_of_enlightenment", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (staff != null)
                {
                    player.Out.SendMessage("The Staff of Enlightenment pulses with energy as you stand on the platform!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage("The staff whispers: 'Your path leads to the ancient teleport platform in Forest Sauvage.'", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    quest.AdvanceQuestStep();
                }
                else
                {
                    player.Out.SendMessage("You need the Staff of Enlightenment to activate this platform.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }
    }

    /// <summary>
    /// Custom NPCArea for the Forest Sauvage teleport platform
    /// </summary>
    public class ForestSauvagePlatformArea : NPCArea
    {
        private const int FOREST_SAUVAGE_REGION = 239; // Forest Sauvage region ID

        public ForestSauvagePlatformArea() : base(new NPCAreaBrain { AggroRange = 500 })
        {
            this.Name = "Ancient Teleport Platform";
            this.GuildName = "Forest Sauvage";
            this.Model = 1;
            this.Size = 1;
            this.Level = 50;
            this.Realm = eRealm.None;
            this.Flags = GameNPC.eFlags.PEACE | GameNPC.eFlags.INVISIBLETOPLAYERS;

            // Forest Sauvage teleport platform coordinates
            this.X = 585976;
            this.Y = 477180;
            this.Z = 2623;
            this.Heading = 3016;
            this.CurrentRegionID = FOREST_SAUVAGE_REGION;
        }

        public override bool AddToWorld()
        {
            if (Brain is NPCAreaBrain areaBrain)
                areaBrain.AggroRange = 500;

            return base.AddToWorld();
        }

        public override bool IsVisibleTo(GameObject checkObject)
        {
            if (checkObject is GamePlayer player)
            {
                return player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM;
            }
            return false;
        }

        public override bool CanEnterArea(BTPlayer player)
        {
            if (QuestDirectorNpcBehaviorService.IsTrackingArea(player, DisplayMessage))
                return true;

            var quest = player.IsDoingQuest(typeof(Quest_TW_ArcOfAges)) as Quest_TW_ArcOfAges;
            return quest != null && quest.CurrentGoal is Step_TravelToForestSauvage;
        }

        public override void OnEnterArea(BTPlayer player)
        {
            base.OnEnterArea(player);
            var quest = player.IsDoingQuest(typeof(Quest_TW_ArcOfAges)) as Quest_TW_ArcOfAges;
            if (quest == null || !(quest.CurrentGoal is Step_TravelToForestSauvage)) return;

            var staff = player.Inventory.GetFirstItemByID("quest_staff_of_enlightenment", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (staff != null)
            {
                player.Out.SendMessage("The Staff of Enlightenment resonates with the ancient platform!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("The staff reveals: 'The Arc of Ages awaits in Hadrian's Wall, guarded by undead Roman Centurions.'", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                quest.AdvanceQuestStep();
            }
        }
    }

    /// <summary>
    /// Custom NPCArea for the Arc of Ages in Hadrian's Wall
    /// </summary>
    public class ArcOfAgesArea : NPCArea
    {
        private const int HADRIANS_WALL_REGION = 239;
        private static GameNPC[] centurions = new GameNPC[5];
        private static bool centurionsSpawned = false;
        private static ECSGameTimer directorArcTimer;

        public ArcOfAgesArea() : base(new NPCAreaBrain { AggroRange = 250 })
        {
            this.Name = "Arc of Ages";
            this.GuildName = "Ancient Ruins";
            this.Model = 1; // Invisible model
            this.Size = 200; // Increased size to better cover the area
            this.Level = 50;
            this.Realm = eRealm.None;
            this.Flags = GameNPC.eFlags.PEACE | GameNPC.eFlags.INVISIBLETOPLAYERS;

            // Adjusted coordinates to be closer to the reported location
            this.X = 634103;
            this.Y = 334977;
            this.Z = 3388;
            this.Heading = 2599;
            this.CurrentRegionID = HADRIANS_WALL_REGION;
        }

        public override bool AddToWorld()
        {
            if (Brain is NPCAreaBrain areaBrain)
                areaBrain.AggroRange = 250; // Increased aggro range to match the larger size

            return base.AddToWorld();
        }

        public override bool IsVisibleTo(GameObject checkObject)
        {
            if (checkObject is GamePlayer player)
            {
                return player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM;
            }
            return false;
        }

        public override bool CanEnterArea(BTPlayer player)
        {
            if (QuestDirectorNpcBehaviorService.IsTrackingArea(player, DisplayMessage))
                return true;

            var quest = player.IsDoingQuest(typeof(Quest_TW_ArcOfAges)) as Quest_TW_ArcOfAges;
            return quest != null && quest.CurrentGoal is Step_FindArcOfAges;
        }

        public override void OnEnterArea(BTPlayer player)
        {
            bool directorQuest = QuestDirectorNpcBehaviorService.IsTrackingArea(player, DisplayMessage);
            base.OnEnterArea(player);

            if (directorQuest)
            {
                if (!centurionsSpawned)
                {
                    SpawnCenturions(player);
                    centurionsSpawned = true;
                }

                directorArcTimer = new ECSGameTimer(player);
                directorArcTimer.Callback = timer =>
                {
                    KillCenturions();
                    directorArcTimer = null;
                    return 0;
                };
                directorArcTimer.Start(5000);
                return;
            }

            var quest = player.IsDoingQuest(typeof(Quest_TW_ArcOfAges)) as Quest_TW_ArcOfAges;
            if (quest == null || !(quest.CurrentGoal is Step_FindArcOfAges step)) return;

            // Debug message to confirm area entry
            player.Out.SendMessage($"DEBUG: Entered Arc of Ages area at {player.X}, {player.Y}, {player.Z}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            var staff = player.Inventory.GetFirstItemByID("quest_staff_of_enlightenment", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (staff != null)
            {
                player.Out.SendMessage("You stand before the Arc of Ages! Ancient power courses through the fallen stones.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                if (!centurionsSpawned)
                {
                    SpawnCenturions(player);
                    centurionsSpawned = true;
                }

                step.StartArcSequence(player);
            }
            else
            {
                player.Out.SendMessage("You sense ancient power here, but you need the Staff of Enlightenment to access it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void SpawnCenturions(BTPlayer player)
        {
            try
            {
                for (int i = 0; i < centurions.Length; i++)
                {
                    centurions[i] = new GameNPC();
                    centurions[i].Name = "Undead Roman Centurion";
                    centurions[i].Model = 108;
                    centurions[i].Size = 50;
                    centurions[i].Level = 40;
                    centurions[i].Realm = eRealm.None;
                    centurions[i].CurrentRegionID = this.CurrentRegionID;

                    // Position centurions around the arc
                    double angle = (2 * Math.PI * i) / centurions.Length;
                    centurions[i].X = this.X + (int)(400 * Math.Cos(angle));
                    centurions[i].Y = this.Y + (int)(400 * Math.Sin(angle));
                    centurions[i].Z = this.Z;
                    centurions[i].Heading = (ushort)Util.Random(0, 4096);

                    // Set health and other stats
                    centurions[i].MaxHealth = 1000;
                    centurions[i].Health = centurions[i].MaxHealth;

                    // Set basic stats
                    centurions[i].Strength = 100;
                    centurions[i].Constitution = 100;
                    centurions[i].Dexterity = 150;
                    centurions[i].Quickness = 150;

                    StandardMobBrain brain = new StandardMobBrain();
                    brain.AggroLevel = 90;
                    brain.AggroRange = 500;
                    centurions[i].SetOwnBrain(brain);

                    // Add to world
                    bool addedSuccessfully = centurions[i].AddToWorld();

                    if (addedSuccessfully)
                    {
                        // Add to aggro list AFTER successfully adding to world
                        brain.AddToAggroList(player, 100);
                        player.Out.SendMessage($"Centurion {i + 1} spawned successfully at {centurions[i].X}, {centurions[i].Y}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        player.Out.SendMessage($"Failed to spawn centurion {i + 1}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }

                player.Out.SendMessage("Five undead Roman Centurions emerge from the shadows, guarding the Arc of Ages!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            }
            catch (System.Exception ex)
            {
                player.Out.SendMessage($"Error spawning centurions: {ex.Message}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        public static void KillCenturions()
        {
            try
            {
                directorArcTimer?.Stop();
                directorArcTimer = null;
                for (int i = 0; i < centurions.Length; i++)
                {
                    if (centurions[i] != null)
                    {
                        if (centurions[i].IsAlive)
                        {
                            centurions[i].Die(null);
                        }
                        centurions[i].RemoveFromWorld();
                        centurions[i] = null;
                    }
                }
                centurionsSpawned = false;
            }
            catch (System.Exception ex)
            {
            }
        }

        public override bool RemoveFromWorld()
        {
            KillCenturions();
            return base.RemoveFromWorld();
        }
    }

    #region Quest Steps

    public class Step_SpeakWithTrainer : BlackthornQuestStep
    {
        public Step_SpeakWithTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with your Academy trainer in Camelot City.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer)
                return;

            trainer.SayTo(wArgs, $"Ah, {wArgs.Name}! Your skills have grown considerably, and Master Vismer has [urgent need] of your abilities once more.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_ArcOfAges)) as Quest_TW_ArcOfAges;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "urgent need":
                    trainer.SayTo(wArgs, $"Indeed. Master Vismer awaits you at the Academy. He speaks of ancient mysteries " +
                                         $"and powerful artifacts that require someone of your [caliber] to retrieve.");
                    break;

                case "caliber":
                    trainer.SayTo(wArgs, $"You have proven yourself worthy of the Academy's most challenging trials. " +
                                         $"Go now to Master Vismer - he will explain what lies ahead on this [path of wisdom].");
                    break;

                case "path of wisdom":
                    trainer.SayTo(wArgs, $"The path you are about to embark upon has been walked by few. It will test " +
                                         $"not only your skills but your understanding of the ancient mysteries. Master " +
                                         $"Vismer awaits your arrival.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer;
        }
    }

    public class Step_SpeakWithVismer_Arc : BlackthornQuestStep
    {
        public Step_SpeakWithVismer_Arc(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with Master Vismer at the Academy in Camelot City.";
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
                npc.SayTo(wArgs, $"Welcome, {wArgs.Name}. The time has come for you to undertake a trial that will " +
                                 $"deepen your understanding of the Academy's most [ancient secrets].");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_ArcOfAges)) as Quest_TW_ArcOfAges;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc.Name == "Master Vismer")
            {
                switch (args.Text)
                {
                    case "ancient secrets":
                        npc.SayTo(wArgs, $"There exists a secretive organization known as the [Lethantis Association]. " +
                                         $"They guard knowledge that predates even our Academy's founding.");
                        break;

                    case "Lethantis Association":
                        npc.SayTo(wArgs, $"Their tower stands hidden in the forests of Campacorentin. You must seek " +
                                         $"them out and present this [scroll] to their representative.");
                        break;

                    case "scroll":
                        var player = this.Player;
                        if (player == null) return;

                        DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_vismer_scroll");
                        if (itemTemplate != null)
                        {
                            GameInventoryItem item = GameInventoryItem.Create(itemTemplate);
                            var existingItem = player.Inventory.GetFirstItemByID("quest_vismer_scroll", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                            if (existingItem == null)
                            {
                                if (player.ReceiveItem(npc, item))
                                {
                                    npc.SayTo(wArgs, $"This scroll bears the seal of the Academy. Present it to Lady Nimue, " +
                                                     $"who serves as the Lethantis Association's liaison with the outside world. " +
                                                     $"The [tower] can be found in the depths of Campacorentin Forest.");
                                }
                                else
                                {
                                    npc.SayTo(wArgs, $"Your bags seem quite full, {wArgs.Name}. Make some space and I'll give you the scroll.");
                                }
                            }
                            else
                            {
                                npc.SayTo(wArgs, $"You already have the scroll I gave you.");
                            }
                        }
                        break;

                    case "tower":
                        var scrollItem = wArgs.Inventory.GetFirstItemByID("quest_vismer_scroll", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (scrollItem != null)
                        {
                            npc.SayTo(wArgs, $"The Lethantis Tower stands within Campacorentin Forest. Look for the ancient " +
                                             $"platforms that surround it, they hold the key to reaching Lady Nimue. " +
                                             $"Step upon the [eastern platform] to begin your journey.");
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"You must first receive the scroll. Speak to me of the [scroll] again.");
                        }
                        break;

                    case "eastern platform":
                        npc.SayTo(wArgs, $"The eastern platform will transport you to where Lady Nimue awaits. " +
                                         $"Be prepared, this journey will take you far from familiar lands, and the " +
                                         $"trials ahead will test every skill you have learned.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_vismer_scroll")
            {
                Player.Out.SendMessage("You have received a sealed scroll from Master Vismer.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            base.OnGiveItemToPlayer(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Vismer" && target is GameNPC;
        }
    }

    public class Step_FindLethantisTower : BlackthornQuestStep
    {
        public Step_FindLethantisTower(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Find the Lethantis Tower in Campacorentin Forest and step onto the Eastern Platform.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.EnterNPCArea && eventArgs is EnterNPCAreaEventArgs args)
            {
                if (args.Area.Name.Contains("Lethantis") && args.Area.Name.Contains("East Platform"))
                {
                    Player.Out.SendMessage("You have found the Lethantis Tower. The eastern platform hums with magical energy.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                }
            }
            base.OnDoAction(action, eventArgs);
        }
    }

    public class Step_TeleportToSnowdonia : BlackthornQuestStep
    {
        public Step_TeleportToSnowdonia(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "You have been teleported to Snowdonia. Find Lady Nimue.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.ChangeZone && eventArgs is ChangeZoneEventArgs args)
            {
                if (args.NewZone?.ID == 20) // Snowdonia
                {
                    Player.Out.SendMessage("You emerge in the mystical realm of Snowdonia. Lady Nimue awaits nearby.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                }
            }
            base.OnDoAction(action, eventArgs);
        }
    }

    public class Step_SpeakWithNimue : BlackthornQuestStep
    {
        public Step_SpeakWithNimue(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Find and speak with Lady Nimue in Snowdonia. Give her the scroll from Master Vismer.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Lady Nimue")
            {
                var scroll = wArgs.Inventory.GetFirstItemByID("quest_vismer_scroll", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (scroll != null)
                {
                    npc.SayTo(wArgs, $"Ah, you bear the seal of the Academy. Master Vismer's [scroll] speaks of your worthiness.");
                }
                else
                {
                    npc.SayTo(wArgs, $"You approach the sacred lake, yet you do not bear the proper credentials. " +
                                     $"Return when you have the Academy's seal.");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_ArcOfAges)) as Quest_TW_ArcOfAges;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc.Name == "Lady Nimue")
            {
                switch (args.Text)
                {
                    case "scroll":
                        var scroll = wArgs.Inventory.GetFirstItemByID("quest_vismer_scroll", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (scroll != null)
                        {
                            wArgs.Inventory.RemoveItem(scroll);
                            wArgs.Out.SendMessage("Lady Nimue takes the scroll and reads it carefully.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            npc.SayTo(wArgs, $"Yes, the Academy seeks the ancient knowledge. Your next trial awaits in the " +
                                             $"depths of Cornwall, where the [Staff of Enlightenment] rests in the hands " +
                                             $"of a forgotten emperor.");
                        }
                        break;

                    case "Staff of Enlightenment":
                        npc.SayTo(wArgs, $"Deep within the Cornwall Catacombs lies an emperor who has slumbered for " +
                                         $"centuries. He guards a staff of immense power, one that will guide you to " +
                                         $"even greater mysteries. Seek the [Forgotten Emperor] in the deepest chambers.");
                        break;

                    case "Forgotten Emperor":
                        npc.SayTo(wArgs, $"The emperor awaits in Catacombs of Cardova. Defeat him to claim " +
                                         $"the Staff of Enlightenment, but know that this is only the [beginning].");
                        break;

                    case "beginning":
                        npc.SayTo(wArgs, $"Once you possess the Staff of Enlightenment, it will guide you to the final " +
                                         $"artifact, the Arc of Ages. But first, you must return to the Lethantis Tower " +
                                         $"and learn what the staff reveals. Go now, and may the ancient wisdom guide you.");

                        this.Quest.AdvanceQuestStep();

                        // Clean up this Nimue instance as the interaction is complete
                        Quest_TW_ArcOfAges.RemoveLadyNimueForPlayer(wArgs.Name);
                        
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Lady Nimue" && target is GameNPC;
        }
    }

    public class Step_KillForgottenEmperor : BlackthornQuestStep
    {
        public Step_KillForgottenEmperor(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Enter Catacombs of Cardova in Cornwall and slay the Forgotten Emperor.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (args.Target.Name.ToLower().Contains("forgotten emperor"))
            {  
                DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_staff_of_enlightenment");
                if (itemTemplate != null)
                {
                    GameInventoryItem staff = GameInventoryItem.Create(itemTemplate);
                    if (player.ReceiveItem(args.Target, staff))
                    {
                        player.Out.SendMessage("You have claimed the Staff of Enlightenment from the Forgotten Emperor!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        this.Quest.AdvanceQuestStep();
                    }
                }
                
            }
            base.OnKillMob(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name.ToLower().Contains("forgotten emperor") && target is GameNPC;
        }
    }

    public class Step_WieldStaffOfEnlightenment : BlackthornQuestStep
    {
        public Step_WieldStaffOfEnlightenment(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Wield the Staff of Enlightenment to learn what comes next.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.ItemEquipped && eventArgs is ItemEquippedArgs args)
            {
                if (args.Item.Id_nb == "quest_staff_of_enlightenment")
                {
                    Player.Out.SendMessage("As you wield the Staff of Enlightenment, it whispers ancient secrets to your mind:", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    Player.Out.SendMessage("'Return to Lethantis to discover what lies beyond this first revelation.'", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                }
            }
            base.OnDoAction(action, eventArgs);
        }
    }

    public class Step_UseLethantisNorthPlatform : BlackthornQuestStep
    {
        public Step_UseLethantisNorthPlatform(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to the Lethantis Tower and stand on the North Platform while wielding the Staff of Enlightenment.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.EnterNPCArea && eventArgs is EnterNPCAreaEventArgs args)
            {
                if (args.Area.Name.Contains("Lethantis") && args.Area.Name.Contains("North Platform"))
                {
                    // Check if player has the staff equipped when entering the area
                    var staff = Player.Inventory.GetFirstItemByID("quest_staff_of_enlightenment", eInventorySlot.RightHandWeapon, eInventorySlot.TwoHandWeapon);
                    if (staff != null)
                    {
                        this.Quest.AdvanceQuestStep();
                    }
                    else
                    {
                        Player.Out.SendMessage("You need the Staff of Enlightenment to activate this platform.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }
            }
            base.OnDoAction(action, eventArgs);
        }
    }

    public class Step_TravelToForestSauvage : BlackthornQuestStep
    {
        public Step_TravelToForestSauvage(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Travel to the ancient teleport platform in Forest Sauvage.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.EnterNPCArea && eventArgs is EnterNPCAreaEventArgs args)
            {
                if (args.Area.Name == "Ancient Teleport Platform")
                {
                    this.Quest.AdvanceQuestStep();
                }
            }
            base.OnDoAction(action, eventArgs);
        }
    }

    public class Step_FindArcOfAges : BlackthornQuestStep
    {
        private bool arcSequenceStarted = false;
        private ECSGameTimer arcTimer = null;

        public Step_FindArcOfAges(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Travel to Hadrian's Wall and find the Arc of Ages near the fallen aqueduct.";
            }
        }

        public void StartArcSequence(BTPlayer player)
        {
            if (arcSequenceStarted) return;
            
            arcSequenceStarted = true;
            player.Out.SendMessage("You stand beneath the Arc of Ages! Ancient power flows through you!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("The undead centurions advance! You must survive for 5 seconds!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            arcTimer = new ECSGameTimer(player);
            arcTimer.Callback = CompleteArcSequence;
            arcTimer.Start(5000); // 5 seconds
        }

        private int CompleteArcSequence(ECSGameTimer timer)
        {
            if (Player != null)
            {
                ArcOfAgesArea.KillCenturions();
                Player.Out.SendMessage("The Arc of Ages pulses with incredible power! The centurions are destroyed!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);

                // Remove staff and give tome
                var staff = Player.Inventory.GetFirstItemByID("quest_staff_of_enlightenment", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (staff != null)
                {
                    Player.Inventory.RemoveItem(staff);
                    Player.Out.SendMessage("The Staff of Enlightenment transforms into something new!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }

                DbItemTemplate tomeTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_tome_of_summoning");
                if (tomeTemplate != null)
                {
                    GameInventoryItem tome = GameInventoryItem.Create(tomeTemplate);
                    if (Player.ReceiveItem(null, tome))
                    {
                        Player.Out.SendMessage("You have received the Tome of Summoning!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        this.Quest.AdvanceQuestStep();
                    }
                }
            }
            return 0;
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.EnterNPCArea && eventArgs is EnterNPCAreaEventArgs args)
            {
                if (args.Area.Name == "Arc of Ages")
                {
                    Player.Out.SendMessage("You have found the Arc of Ages among the fallen aqueduct!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    StartArcSequence(Player);
                }
            }
            base.OnDoAction(action, eventArgs);
        }
    }

    public class Step_ReturnTomeToVismer : BlackthornQuestStep
    {
        public Step_ReturnTomeToVismer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return the Tome of Summoning to Master Vismer at the Academy in Camelot City.";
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
                var tome = wArgs.Inventory.GetFirstItemByID("quest_tome_of_summoning", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (tome != null)
                {
                    wArgs.Inventory.RemoveItem(tome);
                    wArgs.Out.SendMessage("Master Vismer takes the Tome of Summoning and nods approvingly.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    
                    npc.SayTo(wArgs, $"Magnificent! You have completed the trial and proven yourself worthy of the Academy's " +
                                     $"highest honors. Choose your reward, a weapon befitting your newfound wisdom.");
                    this.Quest.AdvanceQuestStep();
                }
                else
                {
                    npc.SayTo(wArgs, $"You must bring me the Tome of Summoning to complete your trial.");
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Vismer" && target is GameNPC;
        }
    }

    #endregion
}
