using DOL.Config;
using DOL.Database;
using DOL.GS.Quests;
using DOL.Logging;
using NUnit.Framework;
using NUnit.Framework.Legacy;
using System.Collections.Generic;
using System.IO;

namespace DOL.GS
{
    internal sealed class QuestExperienceTests
    {
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            var logConfig = new FileInfo("./config/logconfig.xml");

            if (!logConfig.Exists)
                ResourceUtil.ExtractResource("logconfig.xml", logConfig.FullName);

            LoggerManager.Initialize(logConfig.FullName);
        }

        [Test]
        public void OldFrontiersBolsteredQuestRewardIsCappedToRealPlayerLevel()
        {
            int realLevel = 32;
            long level50SizedReward = GamePlayer.GetExperienceAmountForLevel(50) - GamePlayer.GetExperienceAmountForLevel(49);
            long realLevelThirtyPercent = (long)((GamePlayer.GetExperienceAmountForLevel(realLevel + 1) - GamePlayer.GetExperienceAmountForLevel(realLevel)) * 0.30);

            var quest = CreateQuest(level50SizedReward, creator: "Generator");
            var bolsteredPlayer = new QuestExperienceTestPlayer(realLevel: (byte)realLevel, bolsterType: EBolsterType.OldFrontiers, levelToUse: 50);

            long effectiveReward = quest.EffectiveRewardXP(bolsteredPlayer);

            ClassicAssert.AreEqual(realLevelThirtyPercent, effectiveReward);
            ClassicAssert.Less(effectiveReward, level50SizedReward);
        }

        [Test]
        public void OldFrontiersBolsteredQuestRewardKeepsHalfBubbleCapThroughLevelThirty()
        {
            int realLevel = 30;
            long level50SizedReward = GamePlayer.GetExperienceAmountForLevel(50) - GamePlayer.GetExperienceAmountForLevel(49);
            long realLevelHalfBubble = (GamePlayer.GetExperienceAmountForLevel(realLevel + 1) - GamePlayer.GetExperienceAmountForLevel(realLevel)) / 2;

            var quest = CreateQuest(level50SizedReward, creator: "Generator");
            var bolsteredPlayer = new QuestExperienceTestPlayer(realLevel: (byte)realLevel, bolsterType: EBolsterType.OldFrontiers, levelToUse: 50);

            ClassicAssert.AreEqual(realLevelHalfBubble, quest.EffectiveRewardXP(bolsteredPlayer));
        }

        [Test]
        public void NonBolsteredQuestRewardKeepsConfiguredReward()
        {
            long configuredReward = GamePlayer.GetExperienceAmountForLevel(50) - GamePlayer.GetExperienceAmountForLevel(49);
            var quest = CreateQuest(configuredReward, creator: "Generator");
            var normalPlayer = new QuestExperienceTestPlayer(realLevel: 32, bolsterType: EBolsterType.None, levelToUse: 32);

            ClassicAssert.AreEqual(configuredReward, quest.EffectiveRewardXP(normalPlayer));
        }

        [Test]
        public void InFieldQuestRewardIsCappedToPlayerLevelEvenWhenQuestIsNotAboveLevel()
        {
            int realLevel = 43;
            long level50SizedReward = GamePlayer.GetExperienceAmountForLevel(50) - GamePlayer.GetExperienceAmountForLevel(49);
            long realLevelThirtyPercent = (long)((GamePlayer.GetExperienceAmountForLevel(realLevel + 1) - GamePlayer.GetExperienceAmountForLevel(realLevel)) * 0.30);

            var quest = CreateQuest(level50SizedReward, creator: "ZoneTaskGen", minLevel: 37);
            var normalPlayer = new QuestExperienceTestPlayer(realLevel: (byte)realLevel, bolsterType: EBolsterType.None, levelToUse: (byte)realLevel);

            ClassicAssert.AreEqual(realLevelThirtyPercent, quest.EffectiveRewardXP(normalPlayer));
        }

        [Test]
        public void QuestAboveRealPlayerLevelStaysCappedAfterBolsterEnds()
        {
            int realLevel = 32;
            long level50SizedReward = GamePlayer.GetExperienceAmountForLevel(50) - GamePlayer.GetExperienceAmountForLevel(49);
            long realLevelThirtyPercent = (long)((GamePlayer.GetExperienceAmountForLevel(realLevel + 1) - GamePlayer.GetExperienceAmountForLevel(realLevel)) * 0.30);

            var quest = CreateQuest(level50SizedReward, creator: "Generator", minLevel: 48);
            var playerAfterLeavingOldFrontiers = new QuestExperienceTestPlayer(realLevel: (byte)realLevel, bolsterType: EBolsterType.None, levelToUse: (byte)realLevel);

            ClassicAssert.AreEqual(realLevelThirtyPercent, quest.EffectiveRewardXP(playerAfterLeavingOldFrontiers));
        }

        private static DQRewardQ CreateQuest(long rewardXp, string creator, byte minLevel = 1)
        {
            return new DQRewardQ(new DBRewardQuest
            {
                ID = 1,
                Name = "Test Quest",
                StartObject = "{}",
                MinLevel = minLevel,
                MaxLevel = 50,
                MaxCount = 1,
                RewardXP = rewardXp,
                Creator = creator
            }, new List<DBRewardQuestStep>());
        }

        private sealed class QuestExperienceTestPlayer : GamePlayer
        {
            private readonly EBolsterType _bolsterType;
            private readonly byte _levelToUse;

            public QuestExperienceTestPlayer(byte realLevel, EBolsterType bolsterType, byte levelToUse)
                : base(CreateTestClient(), new DbCoreCharacter())
            {
                _bolsterType = bolsterType;
                _levelToUse = levelToUse;
                Level = realLevel;
                Name = $"Level {realLevel} {bolsterType}";
            }

            public override bool Bolstered => _bolsterType != EBolsterType.None;

            public override EBolsterType BolsterType => _bolsterType;

            public override byte BolsterLevel => Bolstered ? _levelToUse : Level;

            public override byte LevelToUse => Bolstered ? _levelToUse : Level;

            private static GameClient CreateTestClient()
            {
                return new GameClient(null)
                {
                    Account = new DbAccount
                    {
                        Language = "EN",
                        Name = "quest-xp-test",
                        Password = "test",
                        Characters = []
                    }
                };
            }
        }
    }
}
