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
using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Timers;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_SpeakWithClPaTrainer), Order = 1)]
    [QuestStep(typeof(Step_TravelToHumberton), Order = 2)]
    [QuestStep(typeof(Step_SpeakWithCouncil), Order = 3)]
    [QuestStep(typeof(Step_KillHarish), Order = 4)]
    [QuestStep(typeof(Step_ReturnToCouncil), Order = 5)]
    [QuestStep(typeof(Step_ReturnToTrainer), Order = 6)]
    public class Quest_TW_AbolishmentOfSacrifice : BlackthornQuest
    {
        // TW - Abolishment of Sacrifice
        public const int QUEST_ID = 700004;
        public const string uuid = "Quest_TW_AbolishmentOfSacrifice";

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public Quest_TW_AbolishmentOfSacrifice(DBRewardQuest dataQuest) : base(dataQuest) { }
        public Quest_TW_AbolishmentOfSacrifice(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest) : base(questingPlayer, charQuest, baseQuest) { }
        public override string Story
        {
            get
            {
                return "The Church faces a dark threat from the cult of a twisted filidh named Harish, who has cursed the " +
                       "sons and daughters of Humberton, drawing them into his evil grasp. The council of Humberton seeks aid " +
                       "from the Church to break this curse and stop the filidh before more innocent lives are lost. You must " +
                       "travel to the twin towers near Humberton and confront Sacrificer Harish in his mountain hideaway. When " +
                       "defeated, his spirit will rise as a shade, but together with the filidhs you've weakened, you must vanquish " +
                       "this ghostly form. Return triumphant with proof of your victory to earn the gratitude of Humberton and the Church.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Travel to Humberton and speak with the council. Locate Sacrificer Harish near the twin towers and " +
                       "defeat both his mortal form and his spectral shade. Return the Humberton Tithe to your trainer as proof " +
                       "of the Church's victory over the curse.";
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

            if (player.HasFinishedQuest(typeof(Quest_TW_ListOfDenial)) == 0)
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
            var tithe = m_questPlayer.Inventory.GetFirstItemByID("quest_humberton_tithe", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (tithe != null)
            {
                m_questPlayer.Inventory.RemoveItem(tithe);
                m_questPlayer.Out.SendMessage("The Humberton Tithe has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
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
                        GameObject.AddDataQuestToCache(new Quest_TW_AbolishmentOfSacrifice(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = QUEST_ID,
                    Name = "Traveler's Way - Abolishment of Sacrifice",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Help Humberton defeat Sacrificer Harish and end the curse.",
                    StoryText = "The Church faces a dark threat from Sacrificer Harish and calls on you to end his curse.",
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
                    Creator = "Quest_TW_AbolishmentOfSacrifice",
                    UUID = uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_AbolishmentOfSacrifice).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = QUEST_ID,
                    Description = "Speak with your trainer in Camelot City about the curse affecting Humberton.",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_AbolishmentOfSacrifice(dbQuest));

                log.Info($"{uuid} initialized in database.");
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize {uuid}: {ex.Message}", ex);
            }
        }
    }

    public static class Quest_TW_AbolishmentOfSacrificeBootstrap
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Quest_TW_AbolishmentOfSacrifice.InitializeQuest();

            if (log.IsInfoEnabled)
                log.Info("Quest_TW_AbolishmentOfSacrificeBootstrap initialized.");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
        }
    }

    public class Step_SpeakWithClPaTrainer : BlackthornQuestStep
    {
        public Step_SpeakWithClPaTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with your trainer in Camelot City about the curse affecting Humberton.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            trainer.SayTo(wArgs, $"Ah, {wArgs.Name}! The Church faces a dire crisis. A dark [curse] has fallen upon the " +
                                 $"innocent people of Humberton, and we need your help to break it.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_AbolishmentOfSacrifice)) as Quest_TW_AbolishmentOfSacrifice;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "curse":
                    trainer.SayTo(wArgs, $"A twisted filidh named Harish has drawn the sons and daughters of Humberton into " +
                                         $"his [cult]. The council there cries out for aid, and only someone of your skill and faith " +
                                         $"can help them.");
                    break;

                case "cult":
                    trainer.SayTo(wArgs, $"You must travel north from Camelot to Humberton. There you will find the council inside " +
                                         $"Castle Humberton. They will direct you to where Harish hides with his followers. " +
                                         $"Go now and [save] the people of Humberton from this dark curse.");
                    break;

                case "save":
                    trainer.SayTo(wArgs, $"The light of the Church guides your path. Confront Harish, break the curse, and return " +
                                         $"with the council's gratitude. I have faith in your resolve, {wArgs.Name}.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer;
        }
    }

    public class Step_TravelToHumberton : BlackthornQuestStep
    {
        public Step_TravelToHumberton(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Travel to Humberton and locate Castle Humberton on the hill north of Camelot.";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.EnterNPCArea && eventArgs is EnterNPCAreaEventArgs args)
            {
                if (args.Area.Name.Contains("Humberton"))
                {
                    Player.Out.SendMessage("You have arrived in the lands of Humberton. Look for Castle Humberton on the hill ahead.",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    this.Quest.AdvanceQuestStep();
                }
            }
            base.OnDoAction(action, eventArgs);
        }
    }

    public class Step_SpeakWithCouncil : BlackthornQuestStep
    {
        public Step_SpeakWithCouncil(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Find and speak with Belef, the council representative in Castle Humberton.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Belef")
                return;

            npc.SayTo(wArgs, $"Thank the gods you have come! The Church sends aid in our [darkest hour]. " +
                             $"Harish's curse has taken hold of our people, and we fear for their souls.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Belef")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_AbolishmentOfSacrifice)) as Quest_TW_AbolishmentOfSacrifice;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "darkest hour":
                    npc.SayTo(wArgs, $"Sacrificer Harish corrupts our youth with promises of power and dark [knowledge]. " +
                                     $"We need someone to confront him and break his hold over Humberton once and for all.");
                    break;

                case "knowledge":
                    npc.SayTo(wArgs, $"He hides in a camp north of the twin towers, accompanied by other twisted filidhs. " +
                                     $"Seek him out beyond the guardians of those towers. " +
                                     $"Harish is powerful and crafty, be prepared for a [fierce battle].");
                    break;

                case "fierce battle":
                    npc.SayTo(wArgs, $"When you have defeated the curse and brought down Harish, return to me with proof of your victory. " +
                                     $"The gratitude of Humberton shall be yours, and you will carry our [tithe] back to the Church.");
                    break;

                case "tithe":
                    npc.SayTo(wArgs, $"Go now, and may the light protect you. Humberton's fate rests in your hands, {wArgs.Name}.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Belef";
        }
    }

    public class Step_KillHarish : BlackthornQuestStep
    {
        private GameNPC shadeOfHarish = null;
        private List<GameNPC> aggressiveFilidhs = new List<GameNPC>();

        public Step_KillHarish(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 2; // Both forms must be defeated
        }

        public override string Description
        {
            get
            {
                return $"Defeat Sacrificer Harish and his spectral shade.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            base.OnInteractWithNPC(args);

            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is GameNPC npc && npc.Name == "Belef")
            {
                npc.SayTo(wArgs, $"Go now, and may the light protect you. Humberton's fate rests in your hands, {wArgs.Name}.");
                npc.SayTo(wArgs, $"Harish hides in a camp north of the twin towers, accompanied by other twisted filidhs.");
            }
            
        }
        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            // First, defeat the mortal form of Harish
            if (args.Target.Name.ToLower().Contains("sacrificer harish"))
            {
                Current++;
                player.Out.SendMessage("Sacrificer Harish falls before you, but his form begins to shimmer...",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                args.Target.Say("Now see my true power as I continue to battle after death!");
                player.Out.SendMessage("A ghostly, shade-like form of Harish materializes before you!",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);

                SpawnShadeOfHarish(args.Target as GameNPC, player);
                ActivateNearbyFilidhs(player);
            }
            // Then, defeat the spectral shade
            else if (args.Target.Name.ToLower().Contains("shade of harish"))
            {
                Current++;
                player.Out.SendMessage("The shade of Harish dissipates into nothingness!",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("As the shade falls, the filidhs nearby collapse as if their strength was tied to his curse!",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                KillAllAggressiveFilidhs();
                GiveQuestItem(player);
            }

            base.OnKillMob(args);
        }

        private void SpawnShadeOfHarish(GameNPC sacrificer, BTPlayer player)
        {
            try
            {
                shadeOfHarish = new GameNPC
                {
                    Name = "Shade of Harish",
                    Model = sacrificer.Model,
                    Size = (byte)(sacrificer.Size + 25),
                    Level = (byte)(sacrificer.Level + 2),
                    Realm = sacrificer.Realm,
                    CurrentRegionID = sacrificer.CurrentRegionID,
                    X = sacrificer.X,
                    Y = sacrificer.Y,
                    Z = sacrificer.Z,
                    Heading = sacrificer.Heading,
                    Flags = GameNPC.eFlags.GHOST
                };

                // Copy base stats
                shadeOfHarish.Strength = sacrificer.Strength;
                shadeOfHarish.Constitution = sacrificer.Constitution;
                shadeOfHarish.Dexterity = sacrificer.Dexterity;
                shadeOfHarish.Quickness = sacrificer.Quickness;
                shadeOfHarish.Intelligence = sacrificer.Intelligence;
                shadeOfHarish.Piety = sacrificer.Piety;
                shadeOfHarish.Empathy = sacrificer.Empathy;
                shadeOfHarish.Charisma = sacrificer.Charisma;

                shadeOfHarish.MaxHealth = sacrificer.MaxHealth;
                shadeOfHarish.Health = shadeOfHarish.MaxHealth;

                StandardMobBrain brain = new StandardMobBrain
                {
                    AggroLevel = 90,
                    AggroRange = 500
                };

                shadeOfHarish.SetOwnBrain(brain);

                if (shadeOfHarish.AddToWorld())
                {
                    brain.AddToAggroList(player, 100);
                    player.Out.SendMessage("The shade of Harish materializes with a bone-chilling wail!",
                                          eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage("ERROR: Failed to spawn the shade of Harish.",
                                          eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            catch (System.Exception ex)
            {
                player.Out.SendMessage($"ERROR spawning shade: {ex.Message}",
                                      eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void ActivateNearbyFilidhs(BTPlayer player)
        {
            try
            {
                foreach (GameNPC filidh in player.GetNPCsInRadius(2000))
                {
                    if (filidh.Name.ToLower().Contains("filidh sacrificer") && filidh.Brain is StandardMobBrain mobBrain)
                    {
                        mobBrain.AddToAggroList(player, 100);
                        aggressiveFilidhs.Add(filidh);
                        player.Out.SendMessage("The filidhs sense their leader's true power and join the battle!",
                                               eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                        filidh.StartAttack(player);                
                    }
                }
            }
            catch (System.Exception ex)
            {
                player.Out.SendMessage($"ERROR activating filidhs: {ex.Message}",
                                      eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void KillAllAggressiveFilidhs()
        {
            try
            {
                foreach (var filidh in aggressiveFilidhs)
                {
                    if (filidh != null && filidh.IsAlive)
                    {
                        filidh.Die(null);
                    }
                }
                aggressiveFilidhs.Clear();
            }
            catch (System.Exception ex)
            {
                Console.WriteLine($"ERROR killing filidhs: {ex.Message}");
            }
        }

        private void GiveQuestItem(BTPlayer player)
        {
            var existingItem = player.Inventory.GetFirstItemByID("quest_humberton_tithe", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (existingItem == null)
            {
                // Check inventory space
                if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    player.Out.SendMessage("Your inventory is full! The Humberton Tithe has been dropped on the ground.",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_humberton_tithe");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem tithe = GameInventoryItem.Create(itemTemplate);
                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(tithe);
                        if (groundItem != null)
                        {
                            groundItem.AddOwner(player);
                        }
                    }
                    return;
                }

                DbItemTemplate tithTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_humberton_tithe");
                if (tithTemplate != null)
                {
                    GameInventoryItem tithe = GameInventoryItem.Create(tithTemplate);
                    if (player.ReceiveItem(null, tithe))
                    {
                        player.Out.SendMessage("You have received the Humberton Tithe! Return it to Belef in Castle Humberton.",
                                              eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        this.Quest.AdvanceQuestStep();
                    }
                    else
                    {
                        player.Out.SendMessage("Your inventory is full! The Humberton Tithe has been dropped on the ground.",
                                              eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(tithe);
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
            if (args.Item.Id_nb == "quest_humberton_tithe")
            {
                Player.Out.SendMessage("You have received the Humberton Tithe as proof of your victory! Return it to Belef in Castle Humberton.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_humberton_tithe")
            {
                Player.Out.SendMessage("You have collected the Humberton Tithe! Return it to Belef in Castle Humberton.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return (target.Name.ToLower().Contains("sacrificer harish") || target.Name.ToLower().Contains("shade of harish"))
                   && target is GameNPC;
        }
    }

    public class Step_ReturnToCouncil : BlackthornQuestStep
    {
        public Step_ReturnToCouncil(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to Belef in Castle Humberton to report your victory.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Belef")
                return;

            var tithe = wArgs.Inventory.GetFirstItemByID("quest_humberton_tithe", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (tithe != null)
            {
                npc.SayTo(wArgs, $"You have done it! Harish is [defeated] and the curse is broken!");
            }
            else
            {
                npc.SayTo(wArgs, $"Have you defeated Sacrificer Harish? Without proof of his destruction, we cannot believe the curse is truly broken.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Belef")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_AbolishmentOfSacrifice)) as Quest_TW_AbolishmentOfSacrifice;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "defeated":
                    npc.SayTo(wArgs, $"The people of Humberton are freed from his dark influence. You have shown the courage " +
                                     $"and faith that our realm desperately needed. Take this [tithe] as our humble gratitude.");
                    break;

                case "tithe":
                    var tithe = wArgs.Inventory.GetFirstItemByID("quest_humberton_tithe", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (tithe != null)
                    {
                        npc.SayTo(wArgs, $"Present this to your trainer in Camelot. It is proof that Humberton stands with the Church, " +
                                         $"and that we are grateful for the aid you have provided. Go with our blessing.");
                        this.Quest.AdvanceQuestStep();
                    }
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Belef";
        }
    }

    public class Step_ReturnToTrainer : BlackthornQuestStep
    {
        public Step_ReturnToTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to your trainer in Camelot with the Humberton Tithe.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var tithe = wArgs.Inventory.GetFirstItemByID("quest_humberton_tithe", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (tithe != null)
            {
                trainer.SayTo(wArgs, $"You have [returned] victorious! The curse is broken, and Humberton is freed from Harish's grip!");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_AbolishmentOfSacrifice)) as Quest_TW_AbolishmentOfSacrifice;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "returned":
                    var tithe = wArgs.Inventory.GetFirstItemByID("quest_humberton_tithe", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (tithe != null)
                    {
                        wArgs.Inventory.RemoveItem(tithe);
                        wArgs.Out.SendMessage("You hand the Humberton Tithe to your trainer.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);

                        trainer.SayTo(wArgs, $"This tithe represents the Church's gratitude and the freedom of an entire region. " +
                                             $"Your faith and courage have saved countless souls from damnation. " +
                                             $"You have truly proven yourself worthy of the highest honors.");
                        this.Quest.AdvanceQuestStep();
                    }
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public static class Quest_TW_AbolishmentOfSacrifice_Initializer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void InitializeQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(Quest_TW_AbolishmentOfSacrifice.uuid));
                if (existingQuest != null)
                {
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == Quest_TW_AbolishmentOfSacrifice.uuid) == false)
                        GameObject.AddDataQuestToCache(new Quest_TW_AbolishmentOfSacrifice(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = Quest_TW_AbolishmentOfSacrifice.QUEST_ID,
                    Name = "Abolishment of Sacrifice",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Break the curse of the filidh Harish and free Humberton from his dark influence.",
                    StoryText = "The Church faces a dark threat from the cult of Harish.",
                    AcceptText = "Speak with your Trainer in Camelot to begin this quest.",
                    MaxCount = 1,
                    MinLevel = 1,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "Quest_TW_AbolishmentOfSacrifice",
                    UUID = Quest_TW_AbolishmentOfSacrifice.uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_AbolishmentOfSacrifice).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = Quest_TW_AbolishmentOfSacrifice.QUEST_ID,
                    Description = "Speak with your Trainer in Camelot",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_AbolishmentOfSacrifice(dbQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize Quest_TW_AbolishmentOfSacrifice: {ex.Message}", ex);
            }
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_AbolishmentOfSacrifice initialized");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_AbolishmentOfSacrifice unloaded");
        }
    }
}