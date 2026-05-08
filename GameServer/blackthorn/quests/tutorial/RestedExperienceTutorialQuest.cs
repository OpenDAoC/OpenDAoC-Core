using System;
using System.Linq;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_LearnAboutRestedExperience), Order = 1)] 
    public class RestedExperienceTutorialQuest : BlackthornQuest
    {
        public const int RESTED_EXPERIENCE_TUTORIAL_QUEST_ID = 888892;
        private const long OneGoldReward = 10000;
        private const int BubblePercent = 10;
        public const string QuestUuid = "RestedExperienceTutorialQuest";

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public RestedExperienceTutorialQuest(DBRewardQuest dataQuest)
            : base(dataQuest)
        {
        }

        public RestedExperienceTutorialQuest(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {
        }

        public override string Story =>
            "A town Healer has offered to explain how rested experience works. Seek out a Healer, listen carefully, and confirm that you understand how to build and spend your rested bonus.";

        public override string QuestLogDescription =>
            "Speak with a Healer about rested experience, then whisper [I understand] to finish the lesson.";

        public override long RewardMoney => OneGoldReward;

        public override long RewardXP => CalculateOneBubbleReward(QuestPlayer);

        public override bool CanObjectStartQuest(GameObject obj)
        {
            return obj is GameHealer;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            return npc is GameHealer;
        }

        internal static bool IsHealer(GameObject target)
        {
            return target is GameHealer;
        }

        public static long CalculateOneBubbleReward(GamePlayer player)
        {
            if (player == null)
                return 0;

            return CalculateOneBubbleRewardForLevel(player.Level);
        }

        public static long CalculateOneBubbleRewardForLevel(int level)
        {
            if (level < 1 || level >= GamePlayer.MAX_LEVEL)
                return 0;

            long currentLevelSpan = GamePlayer.GetExperienceAmountForLevel(level) - GamePlayer.GetExperienceAmountForLevel(level - 1);
            if (currentLevelSpan <= 0)
                return 0;

            return Math.Max(1, currentLevelSpan / BubblePercent);
        }

        internal static void SendRestedExplanation(GamePlayer player, GameNPC healer)
        {
            if (player == null || healer == null)
                return;

            healer.SayTo(player,
                "Rest well, friend. While you are offline, you slowly build a rested bonus.\n" +
                "Your rested bonus now grows linearly for up to seven days offline. After seven full days, your rested buffer is full.\n" +
                "While it lasts, rested grants 50% bonus experience, realm points, bounty points, and crafting progression.\n" +
                "All of those rewards draw from the same rested buffer, so using one kind of bonus still drains the same pool.\n" +
                "If you understand, whisper [I understand] to me and I will mark this lesson complete.");
        }

        public static void InitializeRestedExperienceTutorialQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(QuestUuid));
                if (existingQuest != null)
                {
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == QuestUuid) == false)
                        GameObject.AddDataQuestToCache(new RestedExperienceTutorialQuest(existingQuest));

                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = RESTED_EXPERIENCE_TUTORIAL_QUEST_ID,
                    Name = "Introduction to Rested Experience",
                    Category = "Introduction",
                    StartObject = "{}",
                    Summary = "Speak with a Healer to learn how rested experience works, then confirm that you understand it.",
                    StoryText = "A town Healer has offered to explain how rested experience works. Seek out a Healer, listen carefully, and confirm that you understand how to build and spend your rested bonus.",
                    AcceptText = "Visit a Healer in town. Listen to the lesson, then whisper \"I understand\" to complete it.",
                    MaxCount = 1,
                    MinLevel = 10,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = nameof(RestedExperienceTutorialQuest),
                    UUID = QuestUuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(RestedExperienceTutorialQuest).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = RESTED_EXPERIENCE_TUTORIAL_QUEST_ID,
                    Description = "Speak with a Healer about rested experience",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new RestedExperienceTutorialQuest(dbQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize RestedExperienceTutorialQuest: {ex.Message}", ex);
            }
        }
    }

    public class Step_LearnAboutRestedExperience : BlackthornQuestStep
    {
        public Step_LearnAboutRestedExperience(BTPlayer player, RestedExperienceTutorialQuest quest)
            : base(player, quest)
        {
            Target = 1;
        }

        public override string Description => "Speak with a Healer and listen to their explanation of rested experience.";

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            if (!RestedExperienceTutorialQuest.IsHealer(args?.Target))
                return;

            if (args.Target is GameNPC healer)
                RestedExperienceTutorialQuest.SendRestedExplanation(Player, healer);

        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            if (args.Target is GameHealer healer && args.Text == "I understand")
            {

                if (Current < Target)
                    Quest.AdvanceQuestStep(args.Target);
                if (Quest.GoalsCompleted())
                    Quest.FinishQuest(args.Target);
            }
        }
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return RestedExperienceTutorialQuest.IsHealer(target);
        }
    }
     

}
