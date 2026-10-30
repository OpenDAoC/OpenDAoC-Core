using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using System;
using System.Linq;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_VisitCraftMaster), Order = 1)]
    [QuestStep(typeof(Step_ChoosePrimaryCraft), Order = 2)]
    public class IntroductionToCraftingQuest : BlackthornQuest
    {
        public const int INTRODUCTION_TO_CRAFTING_QUEST_ID = 888891;

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public IntroductionToCraftingQuest(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, RewardQuestTemplate baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {
        }

        public override string Story
        {
            get
            {
                return "At level 5, it is time to decide whether crafting is part of your path. Weaponsmiths forge melee arms, Armorsmiths shape heavier protection, Tailors work cloth and leather, and Fletchers produce bows, arrows, and staves. Spellcrafters socket magical gems into gear, Alchemists brew potions, poisons, dyes, and tinctures, while Siegecrafters build engines of war for realm battles. Review the trades, speak with a Craft Master about the orders, then choose the primary craft you want to pursue.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "";
            }
        }

        public override bool CanObjectStartQuest(GameObject obj)
        {
            return false;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            return GoalsCompleted() && IsRelevantCraftMaster(npc);
        }

        internal void TryCompleteAtChoosePrimaryCraftStep()
        {
            if (CurrentGoal is Step_ChoosePrimaryCraft chooseCraftStep)
                chooseCraftStep.TryCompleteWithExistingPrimaryCraft(obj: null);
        }

        internal static bool IsRelevantCraftMaster(GameObject target)
        {
            return target is MasterCraftNPC || (target is CraftNPC && target is not BasicCraftingMaster);
        }

        internal static bool HasChosenPrimaryCraft(GamePlayer player)
        {
            return player != null &&
                   player.CraftingPrimarySkill != eCraftingSkill.NoCrafting &&
                   player.CraftingPrimarySkill != eCraftingSkill.BasicCrafting;
        }

        public const string uuid = "IntroductionToCraftingQuest";
        public static void  InitializeIntroductionToCraftingQuest()
        {
            try
            { 
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(uuid));
                if (existingQuest != null)
                {
                    log.Info($"Exists");
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == uuid) == false)
                        GameObject.AddDataQuestToCache(existingQuest, typeof(IntroductionToCraftingQuest));

                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = INTRODUCTION_TO_CRAFTING_QUEST_ID,
                    Name = "Introduction to Crafting",
                    Category = "Introduction",
                    StartObject = "{}",
                    Summary = "Speak with a Craft Master, review the crafting orders, and choose your primary craft.",
                    StoryText = "At level 5, it is time to decide whether crafting is part of your path. Weaponsmiths forge melee arms, Armorsmiths shape heavier protection, Tailors work cloth and leather, and Fletchers produce bows, arrows, and staves. Spellcrafters socket magical gems into gear, Alchemists brew potions, poisons, dyes, and tinctures, while Siegecrafters build engines of war for realm battles. Review the trades, speak with a Craft Master about the orders, then choose the primary craft you want to pursue.",
                    AcceptText = "Speak with a Craft Master in town. They will explain the crafting paths, then help you choose your primary craft.",
                    MaxCount = 1,
                    MinLevel = 5,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "IntroductionToCraftingQuest",
                    UUID = uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(IntroductionToCraftingQuest).FullName
                };
                log.Info($"Newnew {dbQuest.ID}");

                GameServer.Database.AddObject(dbQuest);
                log.Info($"Newneweeee {dbQuest.ID}");

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = INTRODUCTION_TO_CRAFTING_QUEST_ID,
                    Description = "Speak with a Craft Master",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(dbQuest, typeof(IntroductionToCraftingQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize IntroductionToCraftingQuest: {ex.Message}", ex);
            }
        }
    }

    public class Step_VisitCraftMaster : BlackthornQuestStep
    {
        public Step_VisitCraftMaster(BTPlayer player, IntroductionToCraftingQuest quest)
            : base(player, quest)
        {
            Current = 0;
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with a Craft Master in town and ask about the crafting orders.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            if (!IntroductionToCraftingQuest.IsRelevantCraftMaster(args.Target))
                return;

            if (Current >= Target)
                return;

            if (IntroductionToCraftingQuest.HasChosenPrimaryCraft(Player))
                Quest.AdvanceQuestStep(args.Target);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return IntroductionToCraftingQuest.IsRelevantCraftMaster(target);
        }
    }

    public class Step_ChoosePrimaryCraft : BlackthornQuestStep
    {
        public Step_ChoosePrimaryCraft(BTPlayer player, IntroductionToCraftingQuest quest)
            : base(player, quest)
        {
            Current = 0;
            Target = 1;
        }

        public override string Description => "Choose a primary craft with a Craft Master.";

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action != EPlayerAction.CraftItem || eventArgs is not ChooseCraftingSkillEventArgs chooseCraftArgs)
                return;

            if (!IntroductionToCraftingQuest.HasChosenPrimaryCraft(Player))
                return;

            if (chooseCraftArgs.Skill != Player.CraftingPrimarySkill)
                return;
            Quest.AdvanceQuestStep();
        }

        public override void OnAdvanceToStep(BTPlayer player)
        {
            TryCompleteWithExistingPrimaryCraft(obj: null);
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            if (!IntroductionToCraftingQuest.IsRelevantCraftMaster(args?.Target))
                return;

            TryCompleteWithExistingPrimaryCraft(args.Target);
        }

        internal void TryCompleteWithExistingPrimaryCraft(GameObject obj)
        {
            if (Current >= Target)
                return;

            if (!IntroductionToCraftingQuest.HasChosenPrimaryCraft(Player))
                return;

            Advance();

            if (Quest.GoalsCompleted())
                Quest.FinishQuest(obj);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return IntroductionToCraftingQuest.IsRelevantCraftMaster(target);
        }
    }

    public static class IntroductionToCraftingQuestBootstrap
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            GameEventMgr.AddHandler(GamePlayerEvent.LevelUp, new DOLEventHandler(OnLevelUp));
            GameEventMgr.AddHandler(GamePlayerEvent.GameEntered, new DOLEventHandler(OnGameEntered));

            if (log.IsInfoEnabled)
                log.Info("IntroductionToCraftingQuest initialized");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            GameEventMgr.RemoveHandler(GamePlayerEvent.LevelUp, new DOLEventHandler(OnLevelUp));
            GameEventMgr.RemoveHandler(GamePlayerEvent.GameEntered, new DOLEventHandler(OnGameEntered));
        }

        private static void OnLevelUp(DOLEvent e, object sender, EventArgs args)
        {
            TryGrantQuest(sender as BTPlayer, announce: true);
        }

        private static void OnGameEntered(DOLEvent e, object sender, EventArgs args)
        {
            TryGrantQuest(sender as BTPlayer, announce: true);
        }

        private static bool _reportedMissingTemplate;

        private static void TryGrantQuest(BTPlayer player, bool announce)
        {
            // Bots never do quests.
            if (player == null || player.Level < 5 || player is DOL.GS.Commands.FakePlayer)
                return;

            if (player.Client?.Account?.DiscordID == "BlackthornSimulator")
                return;

            IntroductionToCraftingQuest activeQuest = player.QuestList.Keys.OfType<IntroductionToCraftingQuest>().FirstOrDefault();
            if (activeQuest != null)
            {
                activeQuest.TryCompleteAtChoosePrimaryCraftStep();
                return;
            }

            if (player.CraftingPrimarySkill != eCraftingSkill.BasicCrafting)
                return;
            RewardQuestTemplate questTemplate = GameObject.DataQuestCache.FirstOrDefault(q => q.DBDataQuest?.UUID == IntroductionToCraftingQuest.uuid);
            if (questTemplate == null)
            {
                // Once: it was logged for every level-up on the server.
                if (_reportedMissingTemplate)
                    return;
                _reportedMissingTemplate = true;
                log.Error($"Missing quest template for IntroductionToCraftingQuest {GameObject.DataQuestCache.Count} quests");

                foreach (var quest in GameObject.DataQuestCache)
                {
                    if (quest.Name.Contains("Craf") == false) continue;

                    log.Info($"{quest.Name} here {quest.ID}... looking for {IntroductionToCraftingQuest.uuid}");
                }
                return;
            }
            if (!questTemplate.CheckQuestQualification(null, player))
            {
                log.Debug($"Player {player.Name} does not qualify for introduction to crafting quest");
                return;
            }

            player.GiveQuest(questTemplate, isSilent: !announce);

            if (announce)
            {
                player.Out.SendMessage("A new introduction quest has been added to your journal: Introduction to Crafting.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
