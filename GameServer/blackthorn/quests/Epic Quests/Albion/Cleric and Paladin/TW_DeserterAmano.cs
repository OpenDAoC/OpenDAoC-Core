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
    [QuestStep(typeof(Step_DA_SpeakWithTrainer), Order = 1)]
    [QuestStep(typeof(Step_TravelAndSpeakWithAdribard), Order = 2)]
    [QuestStep(typeof(Step_KillDeserterAmano), Order = 3)]
    [QuestStep(typeof(Step_ReturnToAdribard), Order = 4)]
    [QuestStep(typeof(Step_SpeakWithMagusCristolos), Order = 5)]
    public class Quest_TW_DeserterAmano : BlackthornQuest
    {
        // TW - Deserter Amano
        public const int QUEST_ID = 700006;
        public const string uuid = "Quest_TW_DeserterAmano";

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public Quest_TW_DeserterAmano(DBRewardQuest dataQuest) : base(dataQuest) { }
        public Quest_TW_DeserterAmano(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest) : base(questingPlayer, charQuest, baseQuest) { }

        public override string Story
        {
            get
            {
                return "A grave heresy threatens the Church. Amano, once a devoted servant of the faith, has abandoned his teachings " +
                       "and now conspires with goblin raiders to prey upon the innocent. Lord Adribard in Avalon Marsh seeks aid to stop " +
                       "this treacherous apostasy. You must journey to the ruins near Tepok's and confront the deserter Amano. Beware, he is " +
                       "not alone, for he has allied with vicious goblins who now serve his dark agenda. Once Amano falls, return to Lord " +
                       "Adribard with news of his death, then seek out Magus Crystolos in the Lethantis Association to claim your reward.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Seek out Lord Adribard in Avalon Marsh and learn of Deserter Amano's location. Defeat him near the ruined house " +
                       "north of Tepok's, then return to Adribard. Finally, visit Magus Crystolos in the Lethantis Association to receive your reward.";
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

            if (player.HasFinishedQuest(typeof(Quest_TW_AbolishmentOfSacrifice)) == 0)
                return false;

            return giver is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc is GameNPC && npc.Name == "Magus Crystolos";
        }

        public override void AbortQuest()
        {
            base.AbortQuest();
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
                        GameObject.AddDataQuestToCache(new Quest_TW_DeserterAmano(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = QUEST_ID,
                    Name = "Traveler's Way - Deserter Amano",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Hunt down Deserter Amano and report to Magus Crystolos.",
                    StoryText = "Amano has betrayed the Church and must be stopped before more innocents are harmed.",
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
                    Creator = "Quest_TW_DeserterAmano",
                    UUID = uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_DeserterAmano).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = QUEST_ID,
                    Description = "Speak with your trainer in Camelot City about the deserter Amano.",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_DeserterAmano(dbQuest));

                log.Info($"{uuid} initialized in database.");
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize {uuid}: {ex.Message}", ex);
            }
        }
    }

    public static class Quest_TW_DeserterAmanoBootstrap
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Quest_TW_DeserterAmano.InitializeQuest();

            if (log.IsInfoEnabled)
                log.Info("Quest_TW_DeserterAmanoBootstrap initialized.");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
        }
    }

    public class Step_DA_SpeakWithTrainer : BlackthornQuestStep
    {
        public Step_DA_SpeakWithTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with your trainer in Camelot City about the deserter Amano.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            trainer.SayTo(wArgs, $"Ah, {wArgs.Name}! The Church has need of your skills. A former brother in faith has [abandoned] " +
                                 $"his vows and now works with the goblin hordes. This treachery must be stopped.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_DeserterAmano)) as Quest_TW_DeserterAmano;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "abandoned":
                    trainer.SayTo(wArgs, $"Deserter Amano has proven himself the enemy of all the Church holds dear. He hides near the " +
                                         $"ruins close to Tepok's in Avalon Marsh, surrounded by his goblin [allies]. Lord Adribard awaits " +
                                         $"your aid in that region.");
                    break;

                case "allies":
                    trainer.SayTo(wArgs, $"Travel to Avalon Marsh and find Lord Adribard. He will brief you on the threat and direct you " +
                                         $"to Amano's location. Go now with the Church's [blessing].");
                    break;

                case "blessing":
                    trainer.SayTo(wArgs, $"May your faith guide your blade. Return victorious, and Magus Crystolos in the Lethantis " +
                                         $"Association will reward your service.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer;
        }
    }

    public class Step_TravelAndSpeakWithAdribard : BlackthornQuestStep
    {
        public Step_TravelAndSpeakWithAdribard(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Travel to Avalon Marsh and speak with Lord Adribard about Deserter Amano's location.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Lord Adribard")
                return;

            npc.SayTo(wArgs, $"Welcome, traveler. I see the Church has [sent] you. You come at a critical time, for treachery " +
                             $"stalks our lands in the form of Deserter Amano.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Lord Adribard")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_DeserterAmano)) as Quest_TW_DeserterAmano;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "sent":
                    npc.SayTo(wArgs, $"Amano was once a brother to our faith, but he has [forsaken] his vows and now allies with the " +
                                     $"goblin filth that plagues this region.");
                    break;

                case "forsaken":
                    npc.SayTo(wArgs, $"He dwells near the ruined house to the north, close to Tepok's. Beware, he is surrounded by " +
                                     $"goblin warriors and a shaman who serve his dark purpose. This will be a [dangerous] undertaking.");
                    break;

                case "dangerous":
                    npc.SayTo(wArgs, $"Once you have brought down this traitor, return to me with word of his [death]. The Church will " +
                                     $"reward your service through Magus Crystolos of the Lethantis Association.");
                    break;

                case "death":
                    npc.SayTo(wArgs, $"Go now and rid us of this plague. Strike swiftly, and may the light of faith protect you.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Lord Adribard";
        }
    }

    public class Step_KillDeserterAmano : BlackthornQuestStep
    {
        public Step_KillDeserterAmano(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Defeat Deserter Amano near the ruined house north of Tepok's.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            if (args.Target.Name == "Amano")
            {
                Current++;
                player.Out.SendMessage("Deserter Amano falls before you, his betrayal finally punished!",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("You must return to Lord Adribard in Adribard's Retreat to report this victory.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("You must return to Lord Adribard in Adribard's Retreat to report this victory.",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }

            base.OnKillMob(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return (target.Name == "Amano")
                   && target is GameNPC;
        }
    }

    public class Step_ReturnToAdribard : BlackthornQuestStep
    {
        public Step_ReturnToAdribard(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to Lord Adribard in Adribard's Retreat to report Amano's death.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Lord Adribard")
                return;

            npc.SayTo(wArgs, $"You have returned! Tell me, is the [threat] to our lands finally extinguished?");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Lord Adribard")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_DeserterAmano)) as Quest_TW_DeserterAmano;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "threat":
                    npc.SayTo(wArgs, $"Amano is [dead]? Excellent! The Church will be pleased to hear of his demise. You have struck " +
                                     $"a blow against treachery itself.");
                    break;

                case "dead":
                    npc.SayTo(wArgs, $"Magus Crystolos of the Lethantis Association awaits word of your victory. Seek him out and deliver " +
                                     $"[greetings] from me. He will ensure you are properly rewarded for your service.");
                    break;

                case "greetings":
                    npc.SayTo(wArgs, $"Go with our thanks, brave warrior. The Church shall not forget this service.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Lord Adribard";
        }
    }

    public class Step_SpeakWithMagusCristolos : BlackthornQuestStep
    {
        public Step_SpeakWithMagusCristolos(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Seek out Magus Crystolos in the Lethantis Association and report Amano's death.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Magus Crystolos")
                return;

            npc.SayTo(wArgs, $"Ah, a messenger from Lord Adribard! I trust you bring [news] of the situation in Avalon Marsh?");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Magus Crystolos")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_DeserterAmano)) as Quest_TW_DeserterAmano;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "news":
                    npc.SayTo(wArgs, $"Amano is [defeated]? This is most welcome. The Church has long been troubled by his treachery. " +
                                     $"You have done a great service to us all.");
                    break;

                case "defeated":
                    npc.SayTo(wArgs, $"Here is your reward, earned through valor and faith. The Lethantis Association commends your " +
                                     $"dedication to ridding this land of heresy.");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Magus Crystolos";
        }
    }

    public static class Quest_TW_DeserterAmano_Initializer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void InitializeQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(Quest_TW_DeserterAmano.uuid));
                if (existingQuest != null)
                {
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == Quest_TW_DeserterAmano.uuid) == false)
                        GameObject.AddDataQuestToCache(new Quest_TW_DeserterAmano(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = Quest_TW_DeserterAmano.QUEST_ID,
                    Name = "Deserter Amano",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Stop the treacherous Deserter Amano who conspires with goblin raiders.",
                    StoryText = "Amano has abandoned his faith and now preys upon the innocent.",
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
                    Creator = "Quest_TW_DeserterAmano",
                    UUID = Quest_TW_DeserterAmano.uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_DeserterAmano).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = Quest_TW_DeserterAmano.QUEST_ID,
                    Description = "Speak with your Trainer in Camelot",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_DeserterAmano(dbQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize Quest_TW_DeserterAmano: {ex.Message}", ex);
            }
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_DeserterAmano initialized");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_DeserterAmano unloaded");
        }
    }
}