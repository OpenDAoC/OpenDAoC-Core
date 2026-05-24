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
using OpenTelemetry.Trace;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Timers;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_CoD_SpeakWithTrainer), Order = 1)]
    [QuestStep(typeof(Step_CoD_SpeakWithLoremaster), Order = 2)]
    [QuestStep(typeof(Step_CoD_ReturnToTrainerForGift), Order = 3)]
    [QuestStep(typeof(Step_CoD_SpeakWithAdribardRetreatTrainers), Order = 4)]
    [QuestStep(typeof(Step_CoD_KillSkeletonsAndErich), Order = 5)]
    [QuestStep(typeof(Step_CoD_ReturnToTrainerFinal), Order = 6)]
    public class Quest_TW_ChainsOfDeath : BlackthornQuest
    {
        // TW - Chains of Death
        public const int QUEST_ID = 700005;
        public const string uuid = "Quest_TW_ChainsOfDeath";

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public Quest_TW_ChainsOfDeath(DBRewardQuest dataQuest) : base(dataQuest) { }
        public Quest_TW_ChainsOfDeath(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest) : base(questingPlayer, charQuest, baseQuest) { }

        public override string Story
        {
            get
            {
                return "The wizards of the Church have broken the seals upon Aricoer's cursed box, discovering not only " +
                       "great wealth but a bone figurine wrapped in an ominous scroll. The scroll speaks of an unholy sacrifice " +
                       "and directs the holder to seek one who wears the honored sacrificial dagger. Your investigation begins " +
                       "with Loremaster Alain at the Academy, who identifies the figurine as a key to dark rituals. The Church " +
                       "has sent couriers to all trainers throughout the realm, and your search leads you to Adribard's Retreat, " +
                       "where you learn of a woman who roams the undead lands of Cornwall. At the ruined Roman villa, you will " +
                       "confront Erich and her skeletal guardians. Armed with a figurine blessed by the Church's holiest prayers, " +
                       "you will uncover the truth and break her curse once and for all.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Speak with your trainer about the figurine found in Aricoer's box. Visit Loremaster Alain at the Academy " +
                       "in Camelot to learn more. Return to your trainer to receive a blessed figurine as a gift. Travel to " +
                       "Adribard's Retreat to gather intelligence about a woman in Cornwall. Journey to the Roman villa ruins in " +
                       "western Cornwall and confront Erich. Defeat her and the giant skeletons guarding her, then return to your " +
                       "trainer in Camelot with proof of your victory.";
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

            if (player.HasFinishedQuest(typeof(Quest_TW_PointOfReason)) == 0)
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

            var figurine = m_questPlayer.Inventory.GetFirstItemByID("quest_bone_figurine", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (figurine != null)
            {
                m_questPlayer.Inventory.RemoveItem(figurine);
                m_questPlayer.Out.SendMessage("The bone figurine has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            var blessedFigurine = m_questPlayer.Inventory.GetFirstItemByID("quest_blessed_figurine", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (blessedFigurine != null)
            {
                m_questPlayer.Inventory.RemoveItem(blessedFigurine);
                m_questPlayer.Out.SendMessage("The blessed figurine has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            var cloak = m_questPlayer.Inventory.GetFirstItemByID("quest_netherwordly_cloak", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (cloak != null)
            {
                m_questPlayer.Inventory.RemoveItem(cloak);
                m_questPlayer.Out.SendMessage("The Netherwordly Cloak has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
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
                        GameObject.AddDataQuestToCache(new Quest_TW_ChainsOfDeath(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = QUEST_ID,
                    Name = "Traveler's Way - Chains of Death",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Investigate Aricoer's artifact and break Erich's curse.",
                    StoryText = "The Church has uncovered a bone figurine tied to unholy sacrifice, and your investigation leads to Erich in Cornwall.",
                    AcceptText = "Speak with your trainer in Camelot City to begin your investigation.",
                    MaxCount = 1,
                    MinLevel = 20,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "Quest_TW_ChainsOfDeath",
                    UUID = uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_ChainsOfDeath).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = QUEST_ID,
                    Description = "Speak with your trainer in Camelot City about the mysterious figurine.",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_ChainsOfDeath(dbQuest));

                log.Info($"{uuid} initialized in database.");
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize {uuid}: {ex.Message}", ex);
            }
        }
    }

    public static class Quest_TW_ChainsOfDeathBootstrap
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Quest_TW_ChainsOfDeath.InitializeQuest();

            if (log.IsInfoEnabled)
                log.Info("Quest_TW_ChainsOfDeathBootstrap initialized.");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
        }
    }

    public class Step_CoD_SpeakWithTrainer : BlackthornQuestStep
    {
        public Step_CoD_SpeakWithTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with your trainer in Camelot City about the mysterious figurine found in Aricoer's sealed box.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            trainer.SayTo(wArgs, $"Ah, {wArgs.Name}! I have momentous news. The wizards have finally broken the seals upon Aricoer's " +
                                 $"cursed box. Within, they found considerable wealth, which has been donated to the Church. But there " +
                                 $"is something far more [ominous] inside as well.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_ChainsOfDeath)) as Quest_TW_ChainsOfDeath;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "ominous":
                    trainer.SayTo(wArgs, $"We have discovered a small bone figurine wrapped in a scroll. The scroll speaks of an " +
                                         $"unholy [sacrifice], and instructs that the holder should seek out one who wears the honored " +
                                         $"sacrificial dagger. This figurine may be the key to unraveling Aricoer's conspiracy.");
                    break;

                case "sacrifice":
                    trainer.SayTo(wArgs, $"We must understand what this object represents and who might possess the sacrificial dagger. " +
                                         $"I am sending you to speak with Loremaster Alain at the Academy here in Camelot. He is a scholar " +
                                         $"of [ancient artifacts] and may be able to shed light on this mystery.");
                    break;

                case "ancient artifacts":
                    trainer.SayTo(wArgs, $"Go to the Academy and find him on the second floor. Return to me once you have learned what " +
                                         $"you can about this cursed object.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public class Step_CoD_SpeakWithLoremaster : BlackthornQuestStep
    {
        public Step_CoD_SpeakWithLoremaster(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Travel to the Academy in Camelot and speak with Loremaster Alain on the second floor.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Loremaster Alain")
                return;

            npc.SayTo(wArgs, $"Greetings, {wArgs.Name}. I sense you have come regarding matters of [ancient] import. What brings " +
                             $"you to the Academy?");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Loremaster Alain")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_ChainsOfDeath)) as Quest_TW_ChainsOfDeath;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "ancient":
                    npc.SayTo(wArgs, $"I have seen artifacts such as this [bone figurine] before. It is a terrible and dark object, " +
                                     $"used to identify the holder as the key to some unholy ritual. Whoever crafted this possessed " +
                                     $"great skill in the carving of bone.");
                    break;

                case "bone figurine":
                    npc.SayTo(wArgs, $"Such objects are often found among the followers of death cults and necromancers. The one who " +
                                     $"wears the [sacrificial dagger] mentioned in your scroll is likely a practitioner of dark magic.");
                    break;

                case "sacrificial dagger":
                    npc.SayTo(wArgs, $"I can tell you little more, I'm afraid. Your trainer may have additional resources at their " +
                                     $"disposal. Return to them with what you have learned, and they may be able to guide you further.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Loremaster Alain";
        }
    }

    public class Step_CoD_ReturnToTrainerForGift : BlackthornQuestStep
    {
        public Step_CoD_ReturnToTrainerForGift(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to your trainer in Camelot with the information from Loremaster Alain.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            trainer.SayTo(wArgs, $"Ah, you have returned. Tell me, what has Loremaster Alain [revealed] about this dark artifact?");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_ChainsOfDeath)) as Quest_TW_ChainsOfDeath;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "revealed":
                    trainer.SayTo(wArgs, $"A key to unholy rituals... This is dire news indeed. The Church has sent [couriers] to all " +
                                         $"our trainers throughout the realm to gather information about this threat.");
                    break;

                case "couriers":
                    trainer.SayTo(wArgs, $"You must seek them out and learn what they know. But first, I am giving you a second figurine " +
                                         $"as a [gift], as custom demands when one delivers news of such importance. This gift has been " +
                                         $"endowed with the holiest of our Church's prayers.");
                    break;

                case "gift":
                    GiveBlessedFigurine(wArgs);
                    trainer.SayTo(wArgs, $"Travel to Adribard's Retreat to the north. Lord Adribard and Lady Lynn, our Paladin and Cleric " +
                                         $"trainers, may have [information] that will aid your investigation.");
                    break;

                case "information":
                    trainer.SayTo(wArgs, $"Go now, and may the light guide your path. Return when you have gathered what you can.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        private void GiveBlessedFigurine(BTPlayer player)
        {
            var existingItem = player.Inventory.GetFirstItemByID("quest_blessed_figurine", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (existingItem == null)
            {
                // Check inventory space
                if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    player.Out.SendMessage("Your inventory is full! The blessed figurine has been dropped on the ground.",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_blessed_figurine");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem figurine = GameInventoryItem.Create(itemTemplate);
                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(figurine);
                        if (groundItem != null)
                        {
                            groundItem.AddOwner(player);
                        }
                    }
                    return;
                }

                DbItemTemplate figTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_blessed_figurine");
                if (figTemplate != null)
                {
                    GameInventoryItem figurine = GameInventoryItem.Create(figTemplate);
                    if (player.ReceiveItem(null, figurine))
                    {
                        player.Out.SendMessage("You have received the blessed figurine! Take it with you to Adribard's Retreat.",
                                              eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        player.Out.SendMessage("Your inventory is full! The blessed figurine has been dropped on the ground.",
                                              eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(figurine);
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
            if (args.Item.Id_nb == "quest_blessed_figurine")
            {
                Player.Out.SendMessage("You have received the blessed figurine as a gift from your trainer! Take it to Adribard's Retreat.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_blessed_figurine")
            {
                Player.Out.SendMessage("You have collected the blessed figurine! Take it to Adribard's Retreat.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public class Step_CoD_SpeakWithAdribardRetreatTrainers : BlackthornQuestStep
    {
        public Step_CoD_SpeakWithAdribardRetreatTrainers(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Travel to Adribard's Retreat and speak with Lord Adribard or Lady Lynn.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || (npc.Name != "Lord Adribard" && npc.Name != "Lady Lynn"))
                return;

            npc.SayTo(wArgs, $"Greetings, {wArgs.Name}. Your trainer has [informed] us of your quest. We may be able to help you.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || (npc.Name != "Lord Adribard" && npc.Name != "Lady Lynn"))
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_ChainsOfDeath)) as Quest_TW_ChainsOfDeath;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "informed":
                    npc.SayTo(wArgs, $"Indeed, we have received word of a [woman] who roams among the undead in Cornwall. Since " +
                                         $"Aricoer was discovered in that dark land, it is likely this woman is connected to his conspiracy.");
                    break;

                case "woman":
                    npc.SayTo(wArgs, $"We believe she is known as Erich, and she holds knowledge of the sacrificial dagger spoken of " +
                                         $"in your scroll. Approach her with [caution]; the spirits guarding her are fierce.");
                    break;

                case "caution":
                    npc.SayTo(wArgs, $"She can be found at the ruins of an old Roman villa, deep in western Cornwall. There are " +
                                         $"giant skeletons guarding the site. Head west along the road from Cornwall Station until you see " +
                                         $"a small [path] leading east.");
                    break;

                case "path":
                    npc.SayTo(wArgs, $"Take the blessed figurine and journey to Cornwall. Use it wisely, and may the Church's prayers " +
                                         $"protect you. Return when you have completed your task.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && (npc.Name == "Lord Adribard" || npc.Name == "Lady Lynn");
        }
    }

    public class Step_CoD_KillSkeletonsAndErich : BlackthornQuestStep
    {
        public Step_CoD_KillSkeletonsAndErich(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Defeat Erich at the Roman villa ruins by presenting the blessed figurine.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Erich")
                return;

            npc.SayTo(wArgs, $"Ah, at last! You have come wearing the [disguise]. I have been expecting one such as you. " +
                             $"Have you brought the figurine?");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Erich")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_ChainsOfDeath)) as Quest_TW_ChainsOfDeath;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "disguise":
                    var blessedFigurine = wArgs.Inventory.GetFirstItemByID("quest_blessed_figurine", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (blessedFigurine != null)
                    {
                        npc.SayTo(wArgs, $"Ah, you do have it! And you have brought a small [gift] as well, how thoughtful. " +
                                         $"Present it to me now!");
                    }
                    else
                    {
                        npc.SayTo(wArgs, $"You do not have the figurine! I cannot help you without it.");
                    }
                    break;

                case "gift":
                    var figurine = wArgs.Inventory.GetFirstItemByID("quest_blessed_figurine", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (figurine != null)
                    {
                        wArgs.Inventory.RemoveItem(figurine);
                        npc.SayTo(wArgs, $"NO! What sorcery is this?! The prayers... the Church's prayers are too powerful!");
                        wArgs.Out.SendMessage("Erich shrieks as the blessed figurine destroys her!",
                                             eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);

                        GiveNetherwordlyCloak(wArgs);
                        ActivateRemainingSkeletons(wArgs);
                        npc.Die(wArgs);
                    }
                    else
                    {
                        npc.SayTo(wArgs, $"You cannot deceive me! You do not truly have the figurine!");
                    }
                    break;
            }
        }

        private void ActivateRemainingSkeletons(BTPlayer player)
        {
            try
            {
                foreach (GameNPC skeleton in player.GetNPCsInRadius(1500))
                {
                    if (skeleton.Name.Contains("Giant Skeleton") && skeleton.IsAlive && skeleton.Brain is StandardMobBrain mobBrain)
                    {
                        mobBrain.AddToAggroList(player, 100);
                        skeleton.StartAttack(player);
                    }
                }
            }
            catch (Exception ex)
            {
                player.Out.SendMessage($"Error activating skeletons: {ex.Message}",
                                      eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void GiveNetherwordlyCloak(BTPlayer player)
        {
            var existingItem = player.Inventory.GetFirstItemByID("quest_netherwordly_cloak", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (existingItem == null)
            {
                // Check inventory space
                if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    player.Out.SendMessage("Your inventory is full! The Netherwordly Cloak has been dropped on the ground.",
                                          eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_netherwordly_cloak");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem cloak = GameInventoryItem.Create(itemTemplate);
                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(cloak);
                        if (groundItem != null)
                        {
                            groundItem.AddOwner(player);
                        }
                    }
                    return;
                }

                DbItemTemplate cloakTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_netherwordly_cloak");
                if (cloakTemplate != null)
                {
                    GameInventoryItem cloak = GameInventoryItem.Create(cloakTemplate);
                    if (player.ReceiveItem(null, cloak))
                    {
                        player.Out.SendMessage("You have received the Netherwordly Cloak as Erich's final gift!",
                                              eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        this.Quest.AdvanceQuestStep();
                    }
                    else
                    {
                        player.Out.SendMessage("Your inventory is full! The Netherwordly Cloak has been dropped on the ground.",
                                              eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(cloak);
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
            if (args.Item.Id_nb == "quest_netherwordly_cloak")
            {
                Player.Out.SendMessage("You have received the Netherwordly Cloak as proof of Erich's defeat! Return it to your trainer in Camelot.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_netherwordly_cloak")
            {
                Player.Out.SendMessage("You have collected the Netherwordly Cloak! Return it to your trainer in Camelot.",
                                      eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Erich";
        }
    }

    public class Step_CoD_ReturnToTrainerFinal : BlackthornQuestStep
    {
        public Step_CoD_ReturnToTrainerFinal(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to your trainer in Camelot with the Netherwordly Cloak as proof of Erich's defeat.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var cloak = wArgs.Inventory.GetFirstItemByID("quest_netherwordly_cloak", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (cloak != null)
            {
                trainer.SayTo(wArgs, $"You have [returned] triumphant! The Netherwordly Cloak speaks to your victory over Erich and " +
                                     $"her unholy servants.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_ChainsOfDeath)) as Quest_TW_ChainsOfDeath;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "returned":
                    var cloak = wArgs.Inventory.GetFirstItemByID("quest_netherwordly_cloak", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (cloak != null)
                    {
                        wArgs.Inventory.RemoveItem(cloak);
                        wArgs.Out.SendMessage("You hand the Netherwordly Cloak to your trainer.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);

                        var blessedFigurine = wArgs.Inventory.GetFirstItemByID("quest_blessed_figurine", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (blessedFigurine != null)
                        {
                            wArgs.Inventory.RemoveItem(blessedFigurine);
                            wArgs.Out.SendMessage("The blessed figurine has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        }

                        var boneFigurine = wArgs.Inventory.GetFirstItemByID("quest_bone_figurine", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (boneFigurine != null)
                        {
                            wArgs.Inventory.RemoveItem(boneFigurine);
                            wArgs.Out.SendMessage("The bone figurine has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        }

                        trainer.SayTo(wArgs, $"The Church is most grateful for your diligent work in uncovering this dark conspiracy. " +
                                             $"You have severed the [chains] that bound Erich to Aricoer's cursed legacy. As a token of " +
                                             $"the Church's appreciation, I present to you a reward befitting your accomplishment.");
                        this.Quest.AdvanceQuestStep();
                    }
                    break;

                case "chains":
                    trainer.SayTo(wArgs, $"You have proven yourself a true servant of the Church, {wArgs.Name}. May you continue to " +
                                         $"walk the righteous path and defend the innocent from the forces of darkness.");
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public static class Quest_TW_ChainsOfDeath_Initializer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void InitializeQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(Quest_TW_ChainsOfDeath.uuid));
                if (existingQuest != null)
                {
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == Quest_TW_ChainsOfDeath.uuid) == false)
                        GameObject.AddDataQuestToCache(new Quest_TW_ChainsOfDeath(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = Quest_TW_ChainsOfDeath.QUEST_ID,
                    Name = "Chains of Death",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Investigate the cursed box and confront Erich in the ruined Roman villa.",
                    StoryText = "The wizards have broken the seals upon Aricoer's cursed box.",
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
                    Creator = "Quest_TW_ChainsOfDeath",
                    UUID = Quest_TW_ChainsOfDeath.uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_ChainsOfDeath).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = Quest_TW_ChainsOfDeath.QUEST_ID,
                    Description = "Speak with your Trainer in Camelot",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_ChainsOfDeath(dbQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize Quest_TW_ChainsOfDeath: {ex.Message}", ex);
            }
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_ChainsOfDeath initialized");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_ChainsOfDeath unloaded");
        }
    }
}