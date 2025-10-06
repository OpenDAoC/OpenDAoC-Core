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
using System.Timers;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_SpeakWithTrainer), Order = 1)]
    [QuestStep(typeof(Step_SpeakWithVismer_Arc), Order = 2)]
    [QuestStep(typeof(Step_FindLethanisTower), Order = 3)]
    [QuestStep(typeof(Step_TeleportToSnowdonia), Order = 4)]
    [QuestStep(typeof(Step_SpeakWithNimue), Order = 5)]
    [QuestStep(typeof(Step_KillForgottenEmperor), Order = 6)]
    [QuestStep(typeof(Step_WieldStaffOfEnlightenment), Order = 7)]
    [QuestStep(typeof(Step_UseLethanisNorthPlatform), Order = 8)]
    [QuestStep(typeof(Step_TravelToForestSauvage), Order = 9)]
    [QuestStep(typeof(Step_FindArcOfAges), Order = 10)]
    [QuestStep(typeof(Step_ReturnTomeToVismer), Order = 11)]
    public class Quest_ArcOfAges : BlackthornQuest
    {
        private static LethanisPlatformArea eastPlatform = null;
        private static LethanisPlatformArea northPlatform = null;
        private static ArcOfAgesArea arcOfAgesArea = null;
        private static ForestSauvagePlatformArea forestSauvagePlatform = null;

        // Academy Epic 40 - The Path of Ancient Wisdom
        public Quest_ArcOfAges(DBRewardQuest dataQuest) : base(dataQuest) { }
        public Quest_ArcOfAges(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest) : base(questingPlayer, charQuest, baseQuest) { }

        [ScriptLoadedEvent]
        public static void CreateSpecialAreas(DOLEvent e, object sender, EventArgs args)
        {
            eastPlatform = new LethanisPlatformArea("East");
            eastPlatform.AddToWorld();

            northPlatform = new LethanisPlatformArea("North");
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
        }

        public override string Story
        {
            get
            {
                return "Your trainer speaks of Master Vismer's urgent need for your skills once more. A path of ancient " +
                       "mysteries awaits, beginning with a mysterious scroll that will lead you to the secretive Lethanis " +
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
                       "path from the Lethanis Association to Lady Nimue, retrieve the Staff of Enlightenment from the " +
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
                if (q.Name == "Legione Perso (Epic 6)" || (q is DQRewardQ dq && dq.ID == 8008))
                {
                    hasCompletedLegionePerso = true;
                    return giver is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
                }
            }

            if (!hasCompletedLegionePerso)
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
        }
    }

    /// <summary>
    /// Custom NPCArea for the Lethanis Platform teleportation
    /// </summary>
    public class LethanisPlatformArea : NPCArea
    {
        private const int CAMPACORENTIN_FOREST_REGION = 2; // Campacorentin Forest region ID
        private readonly string platformType;

        public LethanisPlatformArea(string type)
        {
            platformType = type;
            this.Name = $"Lethanis {type} Platform";
            this.GuildName = "Lethanis Association";
            this.Model = 1; // Invisible model
            this.Size = 50;
            this.Level = 50;
            this.Realm = eRealm.None;
            this.Flags = GameNPC.eFlags.PEACE | GameNPC.eFlags.INVISIBLETOPLAYERS;

            // Lethanis Tower coordinates in Campacorentin Forest
            if (type == "East")
            {
                this.X = 557650; // East Platform
                this.Y = 530850;
            }
            else // North
            {
                this.X = 557450; // North Platform  
                this.Y = 531050;
            }
            this.Z = 3632;
            this.Heading = 2048;
            this.CurrentRegionID = CAMPACORENTIN_FOREST_REGION;
        }

        public override bool AddToWorld()
        {
            bool added = base.AddToWorld();
            if (added)
            {
                NPCAreaBrain brain = new NPCAreaBrain();
                brain.AggroRange = 100;
                SetOwnBrain(brain);
            }
            return added;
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
            var quest = player.IsDoingQuest(typeof(Quest_ArcOfAges)) as Quest_ArcOfAges;
            if (quest != null)
            {
                if (platformType == "East")
                {
                    return quest.CurrentGoal is Step_FindLethanisTower;
                }
                else // North
                {
                    return quest.CurrentGoal is Step_UseLethanisNorthPlatform;
                }
            }
            return false;
        }

        public override void OnEnterArea(BTPlayer player)
        {
            base.OnEnterArea(player);
            var quest = player.IsDoingQuest(typeof(Quest_ArcOfAges)) as Quest_ArcOfAges;
            if (quest == null) return;

            if (platformType == "East" && quest.CurrentGoal is Step_TeleportToSnowdonia)
            {
                player.Out.SendMessage("You step onto the platform and are engulfed in a brilliant flash of light!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                
                // Teleport to Snowdonia near Lady Nimue
                player.MoveTo(20, 341563, 553183, 4992, 1024); // Snowdonia coordinates
                quest.AdvanceQuestStep();
            }
            else if (platformType == "North" && quest.CurrentGoal is Step_UseLethanisNorthPlatform)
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
        private const int FOREST_SAUVAGE_REGION = 22; // Forest Sauvage region ID

        public ForestSauvagePlatformArea()
        {
            this.Name = "Ancient Teleport Platform";
            this.GuildName = "Forest Sauvage";
            this.Model = 1; // Invisible model
            this.Size = 50;
            this.Level = 50;
            this.Realm = eRealm.None;
            this.Flags = GameNPC.eFlags.PEACE | GameNPC.eFlags.INVISIBLETOPLAYERS;

            // Forest Sauvage teleport platform coordinates
            this.X = 488000;
            this.Y = 350000;
            this.Z = 5000;
            this.Heading = 2048;
            this.CurrentRegionID = FOREST_SAUVAGE_REGION;
        }

        public override bool AddToWorld()
        {
            bool added = base.AddToWorld();
            if (added)
            {
                NPCAreaBrain brain = new NPCAreaBrain();
                brain.AggroRange = 100;
                SetOwnBrain(brain);
            }
            return added;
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
            var quest = player.IsDoingQuest(typeof(Quest_ArcOfAges)) as Quest_ArcOfAges;
            return quest != null && quest.CurrentGoal is Step_TravelToForestSauvage;
        }

        public override void OnEnterArea(BTPlayer player)
        {
            base.OnEnterArea(player);
            var quest = player.IsDoingQuest(typeof(Quest_ArcOfAges)) as Quest_ArcOfAges;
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
        private const int HADRIANS_WALL_REGION = 28; // Hadrian's Wall region ID
        private static GameNPC[] centurions = new GameNPC[5];
        private static bool centurionsSpawned = false;

        public ArcOfAgesArea()
        {
            this.Name = "Arc of Ages";
            this.GuildName = "Ancient Ruins";
            this.Model = 1; // Invisible model
            this.Size = 150;
            this.Level = 50;
            this.Realm = eRealm.None;
            this.Flags = GameNPC.eFlags.PEACE | GameNPC.eFlags.INVISIBLETOPLAYERS;

            // Hadrian's Wall fallen aqueduct coordinates
            this.X = 32000;
            this.Y = 13000;
            this.Z = 2500;
            this.Heading = 2048;
            this.CurrentRegionID = HADRIANS_WALL_REGION;
        }

        public override bool AddToWorld()
        {
            bool added = base.AddToWorld();
            if (added)
            {
                NPCAreaBrain brain = new NPCAreaBrain();
                brain.AggroRange = 200;
                SetOwnBrain(brain);
            }
            return added;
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
            var quest = player.IsDoingQuest(typeof(Quest_ArcOfAges)) as Quest_ArcOfAges;
            return quest != null && quest.CurrentGoal is Step_FindArcOfAges;
        }

        public override void OnEnterArea(BTPlayer player)
        {
            base.OnEnterArea(player);
            var quest = player.IsDoingQuest(typeof(Quest_ArcOfAges)) as Quest_ArcOfAges;
            if (quest == null || !(quest.CurrentGoal is Step_FindArcOfAges step)) return;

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
        }

        private void SpawnCenturions(BTPlayer player)
        {
            for (int i = 0; i < centurions.Length; i++)
            {
                centurions[i] = new GameNPC();
                centurions[i].Name = "Undead Roman Centurion";
                centurions[i].Model = 108; // Roman commander model
                centurions[i].Size = 50;
                centurions[i].Level = 40;
                centurions[i].Realm = eRealm.None;
                centurions[i].CurrentRegionID = this.CurrentRegionID;

                // Position centurions around the arc
                double angle = (2 * Math.PI * i) / centurions.Length;
                centurions[i].X = this.X + (int)(100 * Math.Cos(angle));
                centurions[i].Y = this.Y + (int)(100 * Math.Sin(angle));
                centurions[i].Z = this.Z;
                centurions[i].Heading = (ushort)Util.Random(0, 4096);

                centurions[i].MaxHealth = 2000;
                centurions[i].Health = centurions[i].MaxHealth;

                StandardMobBrain brain = new StandardMobBrain();
                brain.AggroLevel = 90;
                brain.AggroRange = 500;
                centurions[i].SetOwnBrain(brain);

                centurions[i].AddToWorld();
                brain.AddToAggroList(player, 100);
            }

            player.Out.SendMessage("Five undead Roman Centurions emerge from the shadows, guarding the Arc of Ages!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
        }

        public static void KillCenturions()
        {
            for (int i = 0; i < centurions.Length; i++)
            {
                if (centurions[i] != null && centurions[i].IsAlive)
                {
                    centurions[i].Die(null);
                }
            }
            centurionsSpawned = false;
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

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_ArcOfAges)) as Quest_ArcOfAges;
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

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_ArcOfAges)) as Quest_ArcOfAges;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc.Name == "Master Vismer")
            {
                switch (args.Text)
                {
                    case "ancient secrets":
                        npc.SayTo(wArgs, $"There exists a secretive organization known as the [Lethanis Association]. " +
                                         $"They guard knowledge that predates even our Academy's founding.");
                        break;

                    case "Lethanis Association":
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
                                                     $"who serves as the Lethanis Association's liaison with the outside world. " +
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
                            npc.SayTo(wArgs, $"The Lethanis Tower stands within Campacorentin Forest. Look for the ancient " +
                                             $"platforms that surround it - they hold the key to reaching Lady Nimue. " +
                                             $"Step upon the [eastern platform] to begin your journey.");
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"You must first receive the scroll. Speak to me of the [scroll] again.");
                        }
                        break;

                    case "eastern platform":
                        npc.SayTo(wArgs, $"The eastern platform will transport you to where Lady Nimue awaits. " +
                                         $"Be prepared - this journey will take you far from familiar lands, and the " +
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

    public class Step_FindLethanisTower : BlackthornQuestStep
    {
        public Step_FindLethanisTower(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Find the Lethanis Tower in Campacorentin Forest and step onto the Eastern Platform.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.EnterNPCArea && eventArgs is EnterNPCAreaEventArgs args)
            {
                if (args.Area.Name == "Lethanis East Platform")
                {
                    Player.Out.SendMessage("You have found the Lethanis Tower. The eastern platform hums with magical energy.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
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

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_ArcOfAges)) as Quest_ArcOfAges;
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
                                         $"centuries. He guards a staff of immense power - one that will guide you to " +
                                         $"even greater mysteries. Seek the [Forgotten Emperor] in the deepest chambers.");
                        break;

                    case "Forgotten Emperor":
                        npc.SayTo(wArgs, $"The emperor awaits near the coordinates of your realm's maps - seek the " +
                                         $"location marked as 25069, 27129 within the catacombs. Defeat him to claim " +
                                         $"the Staff of Enlightenment, but know that this is only the [beginning].");
                        break;

                    case "beginning":
                        npc.SayTo(wArgs, $"Once you possess the Staff of Enlightenment, it will guide you to the final " +
                                         $"artifact - the Arc of Ages. But first, you must return to the Lethanis Tower " +
                                         $"and learn what the staff reveals. Go now, and may the ancient wisdom guide you.");
                        this.Quest.AdvanceQuestStep();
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
                return "Travel to Cornwall Catacombs and find the Forgotten Emperor at location 25069, 27129. Defeat him to claim the Staff of Enlightenment.";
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
                    Player.Out.SendMessage("'Return to Lethanis to discover what lies beyond this first revelation.'", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                }
            }
            base.OnDoAction(action, eventArgs);
        }
    }

    public class Step_UseLethanisNorthPlatform : BlackthornQuestStep
    {
        public Step_UseLethanisNorthPlatform(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to the Lethanis Tower and stand on the North Platform while wielding the Staff of Enlightenment.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.EnterNPCArea && eventArgs is EnterNPCAreaEventArgs args)
            {
                if (args.Area.Name == "Lethanis North Platform")
                {
                    this.Quest.AdvanceQuestStep();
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
                return "Travel to Hadrian's Wall and find the Arc of Ages near the fallen aqueduct at location 32k, 13k. Survive under the arc for 5 seconds.";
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

                    // Complete the quest and give reward choice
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