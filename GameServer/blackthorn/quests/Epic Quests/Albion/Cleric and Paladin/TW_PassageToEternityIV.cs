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
    [QuestStep(typeof(Step_PtE4_SpeakWithRobenFraomar), Order = 1)]
    [QuestStep(typeof(Step_PtE4_SlaySisterBlythe), Order = 2)]
    [QuestStep(typeof(Step_PtE4_ReturnToTrainer), Order = 3)]
    public class Quest_TW_PassageToEternityIV : BlackthornQuest
    {
        // TW - Passage to Eternity IV (Final)
        public const int QUEST_ID = 700010;
        public const string uuid = "Quest_TW_PassageToEternityIV";

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public Quest_TW_PassageToEternityIV(DBRewardQuest dataQuest) : base(dataQuest) { }
        public Quest_TW_PassageToEternityIV(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest) : base(questingPlayer, charQuest, baseQuest) { }
        
        public override string Story
        {
            get
            {
                return "The culmination of all your efforts has led to this final trial. Through your valor and unwavering faith, " +
                       "you have uncovered the darkest secret plaguing Albion - Sister Blythe, once a devoted servant of the Church, " +
                       "has fallen to corruption and now resides deep within the ancient temple of Arawn in Lyonesse. This sacred place, " +
                       "hidden behind the pikemen house, has been defiled by her presence and twisted into a sanctuary of darkness. " +
                       "She commands terrible power and has gathered dark forces around her, making her a formidable adversary that " +
                       "cannot be faced alone. The Church has called upon you, their most trusted champion, to gather your most steadfast " +
                       "companions and venture into the temple's depths. Only by vanquishing Sister Blythe can the passage to eternity " +
                       "be fully realized, the corruption cleansed, and Albion's faithful restored to the light. This is your final test, " +
                       "the ultimate proof of your dedication to the Church and the realm. The fate of countless souls hangs in the balance, " +
                       "and the eyes of Camelot rest upon you. Steel yourself, gather your allies, and walk this final passage with courage, " +
                       "for the darkness must be confronted and the light must prevail. Your journey through the passages of eternity ends here, " +
                       "in the ancient temple where faith and corruption clash in their ultimate confrontation.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Roben Fraomar in Cornwall Station has revealed the final threat - Sister Blythe corrupts the ancient temple " +
                       "of Arawn in Lyonesse, behind the pikemen house. Gather a strong group of allies and venture into the temple " +
                       "to confront and defeat Sister Blythe. She is a powerful foe and cannot be faced alone. When she falls, " +
                       "return to your trainer in Camelot to complete your passage to eternity and receive the Church's highest blessing.";
            }
        }

        public override bool CanObjectStartQuest(GameObject obj)
        {
            // Cornwall Station is in Camelot Hills region (region 2)
            if (obj.CurrentRegionID != 2)
                return false;

            return obj is GameNPC npc && npc.Name == "Roben Fraomar";
        }

        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            if (!base.CheckQuestQualification(giver, player)) return false;

            if (player.CharacterClass.ID != (int)eCharacterClass.Cleric && 
                player.CharacterClass.ID != (int)eCharacterClass.Paladin)
                return false;

            if (player.HasFinishedQuest(typeof(Quest_TW_PassageToEternityIII)) == 0)
                return false;

            return giver is GameNPC npc && npc.Name == "Roben Fraomar";
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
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
                        GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternityIV(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = QUEST_ID,
                    Name = "Traveler's Way - Passage to Eternity IV",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Confront Sister Blythe in the ancient temple of Arawn.",
                    StoryText = "Your final trial leads into Lyonesse where Sister Blythe has fallen to corruption.",
                    AcceptText = "Speak with Roben Fraomar in Cornwall Station to begin the final passage.",
                    MaxCount = 1,
                    MinLevel = 20,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "Quest_TW_PassageToEternityIV",
                    UUID = uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_PassageToEternityIV).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = QUEST_ID,
                    Description = "Speak with Roben Fraomar in Cornwall Station to learn of the final trial.",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternityIV(dbQuest));

                log.Info($"{uuid} initialized in database.");
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize {uuid}: {ex.Message}", ex);
            }
        }
    }

    public static class Quest_TW_PassageToEternityIVBootstrap
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Quest_TW_PassageToEternityIV.InitializeQuest();

            if (log.IsInfoEnabled)
                log.Info("Quest_TW_PassageToEternityIVBootstrap initialized.");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
        }
    }

    public class Step_PtE4_SpeakWithRobenFraomar : BlackthornQuestStep
    {
        public Step_PtE4_SpeakWithRobenFraomar(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with Roben Fraomar in Cornwall Station to learn of the final trial.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Roben Fraomar")
                return;

            npc.SayTo(wArgs, $"{wArgs.Name}, your journey through the passages of eternity has brought you far, but one final trial remains. " +
                            $"What I must tell you now will shake the very foundations of your faith, for the source of all this corruption " +
                            $"is not some distant evil, but one who once walked among us as a [sister of the Church].");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Roben Fraomar")
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityIV)) as Quest_TW_PassageToEternityIV;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "sister of the Church":
                    npc.SayTo(wArgs, $"Sister Blythe. Once, she was a beacon of hope, a devoted servant who tended to the sick and ministered " +
                                     $"to the faithful. But something changed within her. The darkness found a crack in her soul, and through that " +
                                     $"crack, it poured in like poison. Now she has retreated to the ancient temple of Arawn deep within Lyonesse, " +
                                     $"behind the pikemen house, where she corrupts that sacred place with her [twisted presence].");
                    break;

                case "twisted presence":
                    npc.SayTo(wArgs, $"The temple was once a holy site, a place where the faithful could commune with the divine. Now it has become " +
                                     $"her fortress, her sanctuary of darkness. Sister Blythe wields terrible power, {wArgs.Name}. She has been " +
                                     $"corrupted beyond recognition and commands dark forces that would overwhelm even the strongest warrior. " +
                                     $"You cannot face her [alone].");
                    break;

                case "alone":
                    npc.SayTo(wArgs, $"You must gather a group of your most trusted companions, warriors of proven courage and unwavering faith. " +
                                     $"Only together can you hope to stand against Sister Blythe's might. She strikes with unholy fury, and many " +
                                     $"brave souls have fallen to her corrupted power. Fill your group, prepare yourselves thoroughly, and venture " +
                                     $"to the ancient temple in [Lyonesse].");
                    break;

                case "Lyonesse":
                    npc.SayTo(wArgs, $"Travel to Lyonesse and seek out the ancient temple of Arawn. It lies hidden behind the pikemen house, " +
                                     $"concealed from those who do not know where to look. Within its shadowed halls, you will find Sister Blythe. " +
                                     $"She must be confronted, she must be defeated, and the corruption she spreads must be [cleansed].");
                    break;

                case "cleansed":
                    npc.SayTo(wArgs, $"This is the final passage to eternity, {wArgs.Name}. Everything you have fought for, every trial you have " +
                                     $"endured, has led to this moment. The Church has placed its faith in you, and Albion's salvation rests upon " +
                                     $"your shoulders. Gather your allies, steel your resolve, and bring an end to this darkness. When Sister Blythe " +
                                     $"falls, return to your trainer in Camelot. They await news of your [victory or your sacrifice]. May the light " +
                                     $"guide your path through this final trial, champion. Go now, and let faith be your shield and courage be your sword!");
                    break;

                case "victory or your sacrifice":
                    npc.SayTo(wArgs, $"The ancient temple of Arawn in Lyonesse awaits, {wArgs.Name}. Behind the pikemen house, you will find " +
                                     $"the path to Sister Blythe. Do not venture there without a full group at your side. This is the culmination " +
                                     $"of all your efforts. The passage to eternity ends in that temple, one way or another. Go with my blessing, " +
                                     $"and know that the prayers of the faithful go with you into the darkness!");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Roben Fraomar";
        }
    }

    public class Step_PtE4_SlaySisterBlythe : BlackthornQuestStep
    {
        public Step_PtE4_SlaySisterBlythe(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Gather a group and travel to the ancient temple of Arawn in Lyonesse, confront and defeat Sister Blythe.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (player == null) return;

            var currentQuest = player.IsDoingQuest(typeof(Quest_TW_PassageToEternityIV)) as Quest_TW_PassageToEternityIV;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (args.Target.Name.ToLower().Contains("sister blythe"))
            {
                player.Out.SendMessage("Sister Blythe's corrupted form collapses to the temple floor, the darkness within her finally extinguished!",
                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("As her body fades into the shadows, you feel a great weight lift from the ancient temple. The corruption begins to dissipate.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("You have completed the final passage to eternity! Return to your trainer in Camelot to receive the Church's blessing.",
                                      eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                this.Quest.AdvanceQuestStep();
            }

            base.OnKillMob(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name.ToLower().Contains("sister blythe") && target is GameNPC;
        }
    }

    public class Step_PtE4_ReturnToTrainer : BlackthornQuestStep
    {
        public Step_PtE4_ReturnToTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Return to your trainer in Camelot to complete your passage to eternity.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            trainer.SayTo(wArgs, $"{wArgs.Name}! The light around you shines brighter than ever before. I can see in your eyes that the final passage " +
                                 $"has been completed. Sister Blythe has been [vanquished], and the darkness that plagued our realm is no more.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_PassageToEternityIV)) as Quest_TW_PassageToEternityIV;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            switch (args.Text)
            {
                case "vanquished":
                    trainer.SayTo(wArgs, $"Through your courage, your unwavering faith, and your dedication to the Church and the realm, you have " +
                                         $"walked the full passage to eternity and emerged victorious. The corrupted Templars have been cleansed, " +
                                         $"the dark creatures of the Pennine Mountains defeated, the Eye of Arawn slain, the Blue Man vanquished, " +
                                         $"and now Sister Blythe's corruption has been purged from the ancient temple. You have faced every trial, " +
                                         $"overcome every obstacle, and proven yourself worthy of the Church's [highest honors].");
                    break;

                case "highest honors":
                    trainer.SayTo(wArgs, $"The Church recognizes your service, {wArgs.Name}. You are no longer merely a servant of the faith, you are " +
                                         $"a champion of the light, a defender of the realm, and a beacon of hope to all who walk in darkness. Your name " +
                                         $"will be spoken with reverence in the halls of Camelot, and your deeds will be recorded in the annals of our " +
                                         $"sacred history. The passage to eternity is not merely a journey through trials and tribulations, it is a " +
                                         $"transformation of the [soul itself].");
                    break;

                case "soul itself":
                    trainer.SayTo(wArgs, $"You entered this passage as a devoted follower, but you emerge from it as something greater. You have looked " +
                                         $"into the face of corruption and did not flinch. You have stood against overwhelming darkness and did not falter. " +
                                         $"You have walked where others feared to tread and brought light to places long consumed by shadow. This is the " +
                                         $"true meaning of the passage to eternity, to transcend your limitations, to rise above your fears, and to become " +
                                         $"an instrument of divine [justice and mercy].");
                    break;

                case "justice and mercy":
                    trainer.SayTo(wArgs, $"Justice for those who have suffered under the corruption's dark influence. Mercy for those souls who can still " +
                                         $"be saved from its grasp. You have embodied both throughout this journey, {wArgs.Name}. You have shown strength " +
                                         $"when strength was needed and compassion when compassion was required. The Church could ask for no finer champion, " +
                                         $"and Albion could have no braver defender. Your passage to eternity is [complete].");
                    break;

                case "complete":
                    trainer.SayTo(wArgs, $"Go forth, champion of the light, with the Church's eternal blessing upon you. Let your deeds inspire others " +
                                         $"to walk the path of righteousness. Let your courage give hope to those who face the darkness. Let your faith " +
                                         $"be a beacon to guide the lost back to the light. The passage to eternity has transformed you, {wArgs.Name}, " +
                                         $"and through that transformation, you have helped to save not just yourself, but countless others who will benefit " +
                                         $"from your victory over the corruption. Well done, champion. Well done indeed. May the light forever illuminate " +
                                         $"your path, and may you forever walk in the grace of the divine. The Church honors you, Albion honors you, and " +
                                         $"history will remember you. Your passage to eternity is complete, but your legend has only just begun!");
                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public static class Quest_TW_PassageToEternityIV_Initializer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void InitializeQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(Quest_TW_PassageToEternityIV.uuid));
                if (existingQuest != null)
                {
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == Quest_TW_PassageToEternityIV.uuid) == false)
                        GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternityIV(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = Quest_TW_PassageToEternityIV.QUEST_ID,
                    Name = "Passage to Eternity IV",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Face Sister Blythe in the ancient temple of Arawn to complete the passage to eternity.",
                    StoryText = "The culmination of your journey leads to Sister Blythe in the temple of Arawn.",
                    AcceptText = "Speak with Roben Fraomar to begin the final passage.",
                    MaxCount = 1,
                    MinLevel = 1,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "Quest_TW_PassageToEternityIV",
                    UUID = Quest_TW_PassageToEternityIV.uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_PassageToEternityIV).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = Quest_TW_PassageToEternityIV.QUEST_ID,
                    Description = "Speak with Roben Fraomar",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_PassageToEternityIV(dbQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize Quest_TW_PassageToEternityIV: {ex.Message}", ex);
            }
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_PassageToEternityIV initialized");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_PassageToEternityIV unloaded");
        }
    }
}
