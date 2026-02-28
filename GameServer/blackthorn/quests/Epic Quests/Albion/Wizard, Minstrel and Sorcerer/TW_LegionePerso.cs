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
    [QuestStep(typeof(Step_SpeakWithVismerForMission), Order = 1)]
    [QuestStep(typeof(Step_TravelToLlynBarfog), Order = 2)]
    [QuestStep(typeof(Step_FindMonastery), Order = 3)]
    [QuestStep(typeof(Step_ConfrontLunaris), Order = 4)]
    [QuestStep(typeof(Step_EscapeFromMorgana), Order = 5)]
    [QuestStep(typeof(Step_ReturnToVismerAfterEscape), Order = 6)]
    public class Quest_TW_LegionePerso : BlackthornQuest
    {
        private static MonasteryArea monasteryArea = null;

        //Traveler's Way -- Legione Perso
        public Quest_TW_LegionePerso(DBRewardQuest dataQuest)
            : base(dataQuest)
        {

        }
        public Quest_TW_LegionePerso(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {

        }

        [ScriptLoadedEvent]
        public static void CreateMonasteryArea(DOLEvent e, object sender, EventArgs args)
        {
            // Create the monastery area in Llyn Barfog
            monasteryArea = new MonasteryArea();
            monasteryArea.AddToWorld();
        }

        [ScriptUnloadedEvent]
        public static void RemoveMonasteryArea(DOLEvent e, object sender, EventArgs args)
        {
            // Clean up the monastery area when script unloads
            if (monasteryArea != null)
            {
                monasteryArea.RemoveFromWorld();
                monasteryArea = null;
            }
        }

        public override string Story
        {
            get
            {
                return $"Master Vismer reveals the final target in your pursuit to understand the source of necromancy plaguing the realm. " +
                       $"You must travel to Llyn Barfog and find the crumbled monastery where Lunaris Primus Pilus, a Roman commander, " +
                       $"lies restless after a century of peaceful slumber. Armed with sacred spell components, you must confront this " +
                       $"undead commander within the monastery walls - for should he fall outside, he will rise again. " +
                       $"But beware, for Morgana herself watches, and your success may draw her terrible wrath upon you.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Master Vismer has given you spell components and tasked you with finding Lunaris Primus Pilus in the monastery at Llyn Barfog. Confront the undead Roman commander, survive Morgana's intervention, and return to Vismer with your report.";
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

            bool hasCompletedAnimareIIMorti = false;
            foreach (AbstractQuest q in player.GetFinishedQuests())
            {
                if (q.Name == "Animare II Morti (Epic 5)" || (q is DQRewardQ dq && dq.ID == 8007))
                {
                    hasCompletedAnimareIIMorti = true;
                    break;
                }
            }

            if (!hasCompletedAnimareIIMorti)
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
            var item = m_questPlayer.Inventory.GetFirstItemByID("quest_lunaris_spell_components", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (item != null)
            {
                m_questPlayer.Inventory.RemoveItem(item);
                m_questPlayer.Out.SendMessage($"The Lunaris Spell Components have been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }
    }

    /// <summary>
    /// Custom NPCArea for the monastery in Llyn Barfog
    /// </summary>
    public class MonasteryArea : NPCArea
    {
        private const int LLYN_BARFOG_REGION = 239; // Llyn Barfog region ID
        private static GameNPC lunarisInstance = null;

        public MonasteryArea()
        {
            this.Name = "Crumbled Monastery";
            this.GuildName = "Sacred Grounds";
            this.Model = 1; // Invisible model
            this.Size = 1;
            this.Level = 50;
            this.Realm = eRealm.None;
            this.Flags = GameNPC.eFlags.PEACE | GameNPC.eFlags.INVISIBLETOPLAYERS;

            // Set location at the monastery in Llyn Barfog (adjust coordinates as needed)
            this.X = 469026;
            this.Y = 375564;
            this.Z = 5400;
            this.Heading = 2335;
            this.CurrentRegionID = LLYN_BARFOG_REGION;
        }

        public override bool AddToWorld()
        {
            bool added = base.AddToWorld();
            if (added)
            {
                // Always create a new NPCAreaBrain
                NPCAreaBrain brain = new NPCAreaBrain();
                brain.AggroRange = 2000; // Increased range for better detection
                SetOwnBrain(brain);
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
            var quest = player.IsDoingQuest(typeof(Quest_TW_LegionePerso)) as Quest_TW_LegionePerso;
            if (quest != null)
            {
                // Allow entry from Step_FindMonastery onwards
                var monasteryStep = quest.Goals.FirstOrDefault(g => g is Step_FindMonastery);
                if (monasteryStep != null && quest.CurrentGoal != null)
                {
                    bool canEnter = quest.CurrentGoal.GoalIndex >= monasteryStep.GoalIndex;
                    Console.WriteLine($"MonasteryArea: Player {player.Name} can enter: {canEnter} (Current step: {quest.CurrentGoal.GoalIndex}, Monastery step: {monasteryStep.GoalIndex})");
                    return canEnter;
                }
            }
            return false;
        }

        public override void OnEnterArea(BTPlayer player)
        {
            base.OnEnterArea(player);
            player.Out.SendMessage("You enter the crumbled monastery. Ancient stones whisper of forgotten prayers and fallen warriors.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            // Check if player is on the ConfrontLunaris step
            var quest = player.IsDoingQuest(typeof(Quest_TW_LegionePerso)) as Quest_TW_LegionePerso;
            if (quest != null)
            {
                if (quest.CurrentGoal is Step_ConfrontLunaris)
                {
                    SpawnOrAggroLunaris(player);
                }
            }
        }

        public override void OnLeaveArea(BTPlayer player)
        {
            base.OnLeaveArea(player);
            player.Out.SendMessage("You leave the sacred grounds of the monastery behind.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void SpawnOrAggroLunaris(BTPlayer player)
        {
            // Check if Lunaris already exists in the area
            if (lunarisInstance != null && lunarisInstance.IsAlive && lunarisInstance.CurrentRegionID == this.CurrentRegionID)
            {
                // Make Lunaris aggressive toward the entering player
                if (lunarisInstance.Brain is StandardMobBrain brain)
                {
                    brain.AddToAggroList(player, 100);
                    lunarisInstance.StartAttack(player);
                    lunarisInstance.Say("Another intruder dares to disturb my eternal vigil!");
                }
            }
            else
            {
                // Spawn Lunaris Primus Pilus
                SpawnLunaris(player);
            }
        }

        private void SpawnLunaris(BTPlayer player)
        {
            try
            {
                // Validate region before spawning
                if (this.CurrentRegionID == 0)
                {
                    return;
                }

                var region = WorldMgr.GetRegion(this.CurrentRegionID);
                if (region == null)
                {
                    return;
                }

                lunarisInstance = new GameNPC();
                lunarisInstance.Name = "Lunaris Primus Pilus";
                lunarisInstance.Model = 108; // Roman commander model
                lunarisInstance.Size = 55;
                lunarisInstance.Level = 30;
                lunarisInstance.Realm = eRealm.None;
                lunarisInstance.CurrentRegionID = this.CurrentRegionID;

                // Position Lunaris in the monastery area
                lunarisInstance.X = this.X + Util.Random(-200, 200);
                lunarisInstance.Y = this.Y + Util.Random(-200, 200);
                lunarisInstance.Z = this.Z;
                lunarisInstance.Heading = (ushort)Util.Random(0, 4096);

                // Set up stats and equipment
                lunarisInstance.MaxHealth = 3000;
                lunarisInstance.Health = lunarisInstance.MaxHealth;
                
                // Create and equip poleweapon with null checks
                try
                {
                    DbInventoryItem poleweapon = new DbInventoryItem();
                    poleweapon.Model = 27; // Poleweapon model
                    poleweapon.Object_Type = (int)eObjectType.PolearmWeapon;
                    poleweapon.Type_Damage = (int)eDamageType.Thrust;
                    poleweapon.Hand = 1; // Two-handed
                    poleweapon.DPS_AF = 122;
                    poleweapon.SPD_ABS = 40;
                    
                    var weaponItem = GameInventoryItem.Create(poleweapon);
                    if (weaponItem != null && lunarisInstance.Inventory != null)
                    {
                        lunarisInstance.Inventory.AddItem(eInventorySlot.TwoHandWeapon, weaponItem);
                        lunarisInstance.SwitchWeapon(eActiveWeaponSlot.TwoHanded);
                    }
                }
                catch (Exception weaponEx)
                {
                    Console.WriteLine($"Error creating weapon for Lunaris: {weaponEx}");
                }

                // Set brain with null check
                StandardMobBrain mobBrain = new StandardMobBrain();
                mobBrain.AggroLevel = 90;
                mobBrain.AggroRange = 800;
                
                if (lunarisInstance != null)
                {
                    lunarisInstance.SetOwnBrain(mobBrain);
                }

                // Add to world with validation
                if (!lunarisInstance.AddToWorld())
                {
                    lunarisInstance = null;
                    return;
                }
                // Notify all nearby players with null checks
                try
                {
                    var nearbyPlayers = lunarisInstance.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE);
                    if (nearbyPlayers != null)
                    {
                        foreach (GamePlayer nearbyPlayer in nearbyPlayers)
                        {
                            nearbyPlayer?.Out?.SendMessage("An ancient Roman commander emerges from the shadows of the monastery!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                        }
                    }

                    lunarisInstance.Say("Who dares disturb my eternal watch over this sacred ground?");

                    // Make Lunaris immediately aggressive toward the entering player
                    if (player != null && mobBrain != null)
                    {
                        mobBrain.AddToAggroList(player, 100);
                    }
                }
                catch (Exception notifyEx)
                {
                    Console.WriteLine($"Error notifying players of Lunaris spawn: {notifyEx}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Critical error in SpawnLunaris: {ex}");
                
                // Cleanup on error
                if (lunarisInstance != null)
                {
                    try
                    {
                        lunarisInstance.RemoveFromWorld();
                    }
                    catch { }
                    lunarisInstance = null;
                }
            }
        }

        // Clean up method to remove Lunaris when area is removed
        public override bool RemoveFromWorld()
        {
            bool success = true;
            
            try
            {
                CleanupLunaris();
            }
            catch (Exception ex)
            {
                // Log error but continue with removal
                Console.WriteLine($"Quest Epic - Error cleaning up Lunaris during area removal: {ex}");
                success = false;
            }
            
            bool baseResult = base.RemoveFromWorld();
            return success && baseResult;
        }

        // Static method to forcibly clean up Lunaris from anywhere
        public static void CleanupLunaris()
        {
            if (lunarisInstance != null)
            {
                try
                {
                    Console.WriteLine("Quest Epic - MonasteryArea: Cleaning up Lunaris instance");
                    // First try normal removal
                    if (lunarisInstance.ObjectState == GameObject.eObjectState.Active)
                    {
                        lunarisInstance.RemoveFromWorld();
                    }
                    
                    // Force deletion if still exists
                    if (lunarisInstance != null)
                    {
                        lunarisInstance.Delete();
                    }
                }
                catch (Exception ex)
                {
                    // Log the error but continue
                    Console.WriteLine($"Quest Epic - Error removing Lunaris instance: {ex}");
                }
                finally
                {
                    lunarisInstance = null;
                }
            }
        }
    }

    public class Step_SpeakWithVismerForMission : BlackthornQuestStep
    {
        public Step_SpeakWithVismerForMission(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Speak with Master Vismer at the Academy in Camelot City about the final target.";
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
                var components = wArgs.Inventory.GetFirstItemByID("quest_lunaris_spell_components", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (components != null)
                {
                    npc.SayTo(wArgs, $"The hour is upon us. We have chosen our [final target] for your spell. " +
                                     $"It is our hope that in its undoing shall come the knowledge we have sought for so long.");
                }
                else
                {
                    npc.SayTo(wArgs, $"The hour is upon us. We have chosen our [final target] for your spell. " +
                                     $"It is our hope that in its undoing shall come the knowledge we have sought for so long. " +
                                     $"We shall soon know who raises the dead within our realm and what must be done to stop the evil necromancy.");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_LegionePerso)) as Quest_TW_LegionePerso;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc.Name == "Master Vismer")
            {
                switch (args.Text)
                {
                    case "final target":
                        npc.SayTo(wArgs, $"There exists one known as Lunaris Primus Pilus. On his last command he led a force " +
                                         $"against Barfog and perished on the battlefield. Entombed in a monastery, the commander " +
                                         $"has lain peacefully for over a hundred years. With the rise of the dead, the roman " +
                                         $"commander's sleep was broken and he now haunts the crumbled [monastery].");
                        break;

                    case "monastery":
                        npc.SayTo(wArgs, $"You must [put to rest] Lunaris Primus Pilus, but must do so within the walls " +
                                         $"of the monastery. Should he fall outside its walls, he will rise once again.");
                        break;

                    case "put to rest":
                        var player = this.Player;
                        if (player == null)
                            return;

                        DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_lunaris_spell_components");
                        if (itemTemplate != null)
                        {
                            GameInventoryItem item = GameInventoryItem.Create(itemTemplate);
                            var existingItem = player.Inventory.GetFirstItemByID("quest_lunaris_spell_components", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                            if (existingItem == null)
                            {
                                if (player.ReceiveItem(npc, item))
                                {
                                    npc.SayTo(wArgs, $"Use your spell as instructed. This is no different from the last. " +
                                                     $"Here are your [components], hopefully they are strong enough for the deed " +
                                                     $"that lay before you. Good luck! Do not hesitate to join forces with others " +
                                                     $"to accomplish this task.");
                                }
                                else
                                {
                                    npc.SayTo(wArgs, $"Your bags seem quite full, {wArgs.Name}. Make some space and I'll give you the components.");
                                }
                            }
                            else
                            {
                                npc.SayTo(wArgs, $"You already have the spell components.");
                            }
                        }
                        break;

                    case "components":
                        var componentsItem = wArgs.Inventory.GetFirstItemByID("quest_lunaris_spell_components", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (componentsItem != null)
                        {
                            npc.SayTo(wArgs, $"You must go to Llyn Barfog to find the monastery where Lunaris Primus Pilus dwells. " +
                                             $"Head towards the guard tower then north to the monastery. Be prepared - this may be " +
                                             $"more dangerous than you anticipate. [Good luck]!");
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"You must first receive the spell components. Speak of putting the commander to [rest] again.");
                        }
                        break;

                    case "Good luck":
                        npc.SayTo(wArgs, $"Remember, you must confront Lunaris Primus Pilus within the monastery walls. " +
                                         $"Should dark forces intervene, trust in your training and escape if necessary. " +
                                         $"Return to me with whatever knowledge you gain from this encounter.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_lunaris_spell_components")
            {
                Player.Out.SendMessage("You have received the Lunaris Spell Components.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            base.OnGiveItemToPlayer(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Vismer" && target is GameNPC;
        }
    }

    public class Step_TravelToLlynBarfog : BlackthornQuestStep
    {
        public Step_TravelToLlynBarfog(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Travel to Llyn Barfog and locate the guard tower.";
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
                npc.SayTo(wArgs, $"You must travel to Llyn Barfog and find the crumbled monastery. " +
                                 $"Head towards the guard tower, then north to locate where Lunaris Primus Pilus dwells.");
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.ChangeZone && eventArgs is ChangeZoneEventArgs args)
            {
                if (args.NewZone?.ID == 7) // Llyn Barfog
                {
                    Player.Out.SendMessage("You have arrived in Llyn Barfog. Go north from the guard tower and head to the monastery.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                }
            }
            base.OnDoAction(action, eventArgs);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Vismer" && target is GameNPC;
        }
    }

    public class Step_FindMonastery : BlackthornQuestStep
    {
        public Step_FindMonastery(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Find the crumbled monastery north of the guard tower in Llyn Barfog.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.EnterNPCArea && eventArgs is EnterNPCAreaEventArgs args)
            {
                if (args.Area.Name == "Crumbled Monastery")
                {
                    Player.Out.SendMessage("You have found the crumbled monastery. The air is thick with ancient sorrow and unrest.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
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
                npc.SayTo(wArgs, $"Find the monastery north of the guard tower in Llyn Barfog. " +
                                 $"There you will confront Lunaris Primus Pilus within its sacred walls.");
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Vismer" && target is GameNPC;
        }
    }

    public class Step_ConfrontLunaris : BlackthornQuestStep
    {
        private bool lunarisEngaged = false;
        private bool morganaAppeared = false;
        private bool playerInMonastery = false;
        private GameNPC morgana = null;
        private GameNPC lunaris = null;
        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(typeof(Step_ConfrontLunaris));

        public Step_ConfrontLunaris(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Confront Lunaris Primus Pilus within the monastery walls.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.EnterNPCArea && eventArgs is EnterNPCAreaEventArgs args)
            {
                if (args.Area.Name == "Crumbled Monastery")
                {
                    playerInMonastery = true;
                }
            }
            else if (action == EPlayerAction.LeaveNPCArea && eventArgs is LeaveNPCAreaEventArgs leaveArgs)
            {
                if (leaveArgs.Area.Name == "Crumbled Monastery")
                {
                    playerInMonastery = false;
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

            if (npc.Name.ToLower().Contains("lunaris primus pilus") && !lunarisEngaged)
            {
                // Check if player is within the monastery area
                if (!playerInMonastery)
                {
                    wArgs.Out.SendMessage("You must confront Lunaris Primus Pilus within the monastery walls!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                var components = wArgs.Inventory.GetFirstItemByID("quest_lunaris_spell_components", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (components == null)
                {
                    wArgs.Out.SendMessage("You need the Lunaris Spell Components to confront the commander.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                lunaris = npc;
                lunarisEngaged = true;
                npc.Say("Who dares disturb my eternal watch? You will join the fallen beneath my command!");
                // Start aggro after a brief delay to allow Morgana to spawn
                var lunarisAggroTimer = new ECSGameTimer(npc);
                lunarisAggroTimer.Callback = StartLunarisAggro;
                lunarisAggroTimer.Start(2000);
            }
        }

        private int StartLunarisAggro(ECSGameTimer timer)
        {
            if (lunaris != null && Player != null)
            {   
                // Set lunaris as aggressive toward the player
                if (lunaris.Brain is StandardMobBrain brain)
                {
                    brain.AddToAggroList(Player, 100);
                }

                // Spawn Morgana after a brief moment
                var morganaSpawnTimer = new ECSGameTimer(lunaris);
                morganaSpawnTimer.Callback = SpawnMorgana;
                morganaSpawnTimer.Start(3000);
            }
            return 0; // Timer should not repeat
        }

        private int SpawnMorgana(ECSGameTimer timer)
        {
            if (!morganaAppeared && Player != null)
            {
                morganaAppeared = true;
                // Spawn Morgana
                morgana = new GameNPC();
                morgana.Name = "Morgana";
                morgana.Model = 65; // Female caster model
                morgana.Size = 50;
                morgana.Level = 90;
                morgana.Realm = eRealm.None;
                morgana.CurrentRegionID = Player.CurrentRegionID;

                morgana.X = Player.X + Util.Random(-300, 300);
                morgana.Y = Player.Y + Util.Random(-300, 300);
                morgana.Z = Player.Z;
                morgana.Heading = (ushort)Util.Random(0, 4096);

                morgana.MaxHealth = 10000;
                morgana.Health = morgana.MaxHealth;

                // Create inventory template for Morgana with black robe
                GameNpcInventoryTemplate morganaTemplate = new GameNpcInventoryTemplate();
                morganaTemplate.AddNPCEquipment(eInventorySlot.TorsoArmor, 58, 43); // Black robe model 58, color 43
                morgana.Inventory = morganaTemplate.CloseTemplate();


                if (!morgana.AddToWorld())
                {
                    Console.WriteLine("Step_ConfrontLunaris: Failed to add Morgana to world");
                    return 0;
                }
                // Morgana's dramatic entrance
                foreach (GamePlayer nearbyPlayer in morgana.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    nearbyPlayer.Out.SendMessage("Dark energies swirl as a powerful presence manifests!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                }

                morgana.Say("FOOL! You have meddled in my affairs for too long! Even now, as I take your only source of information, those idiots within your order learn of their failure.");

                // Morgana kills Lunaris after a delay
                var morganaKillTimer = new ECSGameTimer(morgana);
                morganaKillTimer.Callback = MorganaKillsLunaris;
                morganaKillTimer.Start(3000);
            }
            return 0; // Timer should not repeat
        }

        private int MorganaKillsLunaris(ECSGameTimer timer)
        {
            if (morgana != null && lunaris != null && Player != null)
            {
                // Remove components from player's inventory
                var components = Player.Inventory.GetFirstItemByID("quest_lunaris_spell_components", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (components != null)
                {
                    Player.Inventory.RemoveItem(components);
                    Player.Out.SendMessage("Your spell components crumble to dust as Morgana's power overwhelms them!", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
                }

                // Morgana "kills" Lunaris
                lunaris.Health = 0;
                lunaris.Die(morgana);

                morgana.Say("They watch even now! Let them now realize that trust should not have been put into one so weak. Prepare yourself, thy end is at hand.");

                // Morgana threatens the player, then tells them to flee
                var morganaThreatsTimer = new ECSGameTimer(morgana);
                morganaThreatsTimer.Callback = MorganaThreatsAndDismissal;
                morganaThreatsTimer.Start(4000);
            }
            return 0; // Timer should not repeat
        }

        private int MorganaThreatsAndDismissal(ECSGameTimer timer)
        {          
            if (morgana != null && Player != null)
            {       
                morgana.Say("Flee while you still have breath! My children await on your voyage home!");
                
                Player.Out.SendMessage("Morgana's terrible power radiates through the monastery. You must escape immediately!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                Player.Out.SendMessage("RUN back to Master Vismer!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                // Advance to escape step
                this.Quest.AdvanceQuestStep();

                // Remove Morgana after a delay
                var removeMorganaTimer = new ECSGameTimer(morgana);
                removeMorganaTimer.Callback = RemoveMorgana;
                removeMorganaTimer.Start(10000);
            }
            return 0; // Timer should not repeat
        }

        private int RemoveMorgana(ECSGameTimer timer)
        {          
            if (morgana != null)
            {
                morgana.Say("This is not over, mortal...");
                morgana.RemoveFromWorld();
                morgana = null;
            }
            return 0; // Timer should not repeat
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name.ToLower().Contains("lunaris primus pilus") && target is GameNPC;
        }
    }

    public class Step_EscapeFromMorgana : BlackthornQuestStep
    {
        private bool hasLeftMonastery = false;

        public Step_EscapeFromMorgana(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Escape from the monastery and flee Morgana's wrath!";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.LeaveNPCArea && eventArgs is LeaveNPCAreaEventArgs args)
            {
                if (args.Area.Name == "Crumbled Monastery" && !hasLeftMonastery)
                {
                    hasLeftMonastery = true;
                    Player.Out.SendMessage("You have escaped the monastery! Continue fleeing back to Master Vismer in Camelot.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                }
            }

            base.OnDoAction(action, eventArgs);
        }
    }

    public class Step_ReturnToVismerAfterEscape : BlackthornQuestStep
    {
        public Step_ReturnToVismerAfterEscape(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Return to Master Vismer at the Academy in Camelot City and report what happened.";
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
                npc.SayTo(wArgs, $"By the light! You have returned, though I sense great [turmoil] in your aura. " +
                                 $"Tell me quickly,  what transpired at the monastery? Did you confront Lunaris Primus Pilus?");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_LegionePerso)) as Quest_TW_LegionePerso;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
            {
                return;
            }

            if (npc.Name == "Master Vismer")
            {
                switch (args.Text)
                {
                    case "turmoil":
                        npc.SayTo(wArgs, $"I feared as much. The dark energies that cling to you speak of a terrible [encounter]. " +
                                        $"What happened when you reached Lunaris Primus Pilus?");
                        break;

                    case "encounter":
                        npc.SayTo(wArgs, $"Speak plainly, did you find the Roman commander? Was the mission [successful]?");
                        break;

                    case "successful":
                        npc.SayTo(wArgs, $"I see in your eyes that the mission did not go as planned. Tell me of [Morgana]'s intervention, " +
                                        $"for her dark presence still lingers about you like a shroud.");
                        break;

                    case "Morgana":
                        npc.SayTo(wArgs, $"So she revealed herself at last! The dark sorceress who has been raising the dead throughout " +
                                        $"our realm. This confirms our worst fears - we are dealing with power beyond mortal ken. " +
                                        $"Your [survival] is a miracle in itself.");
                        break;

                    case "survival":
                        npc.SayTo(wArgs, $"Indeed, you have done far more than we dared hope. Though Lunaris Primus Pilus was not laid to rest " +
                                        $"by your hand, Morgana's appearance has revealed the true source of our troubles. " +
                                        $"The knowledge you have brought us is invaluable, even if it comes with [grave implications].");
                        break;

                    case "grave implications":
                        npc.SayTo(wArgs, $"Morgana is no mere necromancer, but an ancient evil that has festered in the shadows. " +
                                        $"Your courage in the face of such darkness has not gone unnoticed. Rest now, for greater " +
                                        $"trials await us all. The Order must prepare for what is to come.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Vismer" && target is GameNPC;
        }
    }
}