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
            long level50SizedReward = GetExperienceSpan(GamePlayer.MAX_LEVEL);
            long realLevelThirtyPercent = (long)(GetExperienceSpan(realLevel) * 0.30);

            var quest = CreateQuest(level50SizedReward, creator: "Generator");
            var bolsteredPlayer = new QuestExperienceTestPlayer(realLevel: (byte)realLevel, bolsterType: EBolsterType.OldFrontiers, levelToUse: 50);

            long effectiveReward = quest.EffectiveRewardXP(bolsteredPlayer);

            ClassicAssert.AreEqual(realLevelThirtyPercent, effectiveReward);
            ClassicAssert.Less(effectiveReward, level50SizedReward);
        }

        [Test]
        public void OldFrontiersBolsteredQuestRewardUsesThreeBubbleCapThroughLevelThirty()
        {
            int realLevel = 30;
            long level50SizedReward = GetExperienceSpan(GamePlayer.MAX_LEVEL);
            long realLevelThreeBubbles = (long)(GetExperienceSpan(realLevel) * 0.30);

            var quest = CreateQuest(level50SizedReward, creator: "Generator");
            var bolsteredPlayer = new QuestExperienceTestPlayer(realLevel: (byte)realLevel, bolsterType: EBolsterType.OldFrontiers, levelToUse: 50);

            ClassicAssert.AreEqual(realLevelThreeBubbles, quest.EffectiveRewardXP(bolsteredPlayer));
        }

        [Test]
        public void NonBolsteredQuestRewardKeepsConfiguredReward()
        {
            long configuredReward = GetExperienceSpan(GamePlayer.MAX_LEVEL);
            var quest = CreateQuest(configuredReward, creator: "Generator");
            var normalPlayer = new QuestExperienceTestPlayer(realLevel: 32, bolsterType: EBolsterType.None, levelToUse: 32);

            ClassicAssert.AreEqual(configuredReward, quest.EffectiveRewardXP(normalPlayer));
        }

        [Test]
        public void InFieldQuestRewardIsCappedToPlayerLevelEvenWhenQuestIsNotAboveLevel()
        {
            int realLevel = 43;
            long level50SizedReward = GetExperienceSpan(GamePlayer.MAX_LEVEL);
            long realLevelThirtyPercent = (long)(GetExperienceSpan(realLevel) * 0.30);

            var quest = CreateQuest(level50SizedReward, creator: "ZoneTaskGen", minLevel: 37);
            var normalPlayer = new QuestExperienceTestPlayer(realLevel: (byte)realLevel, bolsterType: EBolsterType.None, levelToUse: (byte)realLevel);

            ClassicAssert.AreEqual(realLevelThirtyPercent, quest.EffectiveRewardXP(normalPlayer));
        }

        [Test]
        public void GeneratedZoneQuestUsesRewardForLevelXPWhenConfigured()
        {
            int realLevel = 43;
            int recommendedLevel = 50;
            long legacyReward = 1;
            double generatedMultiplier = 1000.5;
            long recommendedLevelReward = (long)(generatedMultiplier * GameLiving.XPForLiving[recommendedLevel]);
            long playerLevelThreeBubbles = (long)(GetExperienceSpan(realLevel) * 0.30);

            var quest = CreateQuest(legacyReward, creator: "ZoneTaskGen", rewardForLevelXp: generatedMultiplier, recommendedLevel: (byte)recommendedLevel);
            var normalPlayer = new QuestExperienceTestPlayer(realLevel: (byte)realLevel, bolsterType: EBolsterType.None, levelToUse: (byte)realLevel);

            ClassicAssert.AreEqual(recommendedLevelReward, quest.RewardXP);
            ClassicAssert.AreEqual(recommendedLevelReward, quest.EffectiveRewardXPForLevel(realLevel, capRewardToPlayerLevel: false));
            ClassicAssert.AreEqual(playerLevelThreeBubbles, quest.EffectiveRewardXP(normalPlayer));
        }

        [Test]
        public void QuestAboveRealPlayerLevelStaysCappedAfterBolsterEnds()
        {
            int realLevel = 32;
            long level50SizedReward = GetExperienceSpan(GamePlayer.MAX_LEVEL);
            long realLevelThirtyPercent = (long)(GetExperienceSpan(realLevel) * 0.30);

            var quest = CreateQuest(level50SizedReward, creator: "Generator", minLevel: 48);
            var playerAfterLeavingOldFrontiers = new QuestExperienceTestPlayer(realLevel: (byte)realLevel, bolsterType: EBolsterType.None, levelToUse: (byte)realLevel);

            ClassicAssert.AreEqual(realLevelThirtyPercent, quest.EffectiveRewardXP(playerAfterLeavingOldFrontiers));
        }

        [Test]
        public void ExperiencePercentPreservesFractionalQuestRewards()
        {
            const int playerLevel = 49;
            long levelSpanXp = GetExperienceSpan(playerLevel);
            long halfPercentReward = levelSpanXp / 200;
            var quest = CreateQuest(halfPercentReward, creator: "Generator");
            var player = new QuestExperienceTestPlayer(realLevel: playerLevel, bolsterType: EBolsterType.None, levelToUse: playerLevel);

            ClassicAssert.AreEqual(0.5f, quest.ExperiencePercent(player), 0.001f);
            ClassicAssert.AreEqual(0.5f, quest.ExperiencePercent(playerLevel), 0.001f);
            ClassicAssert.AreEqual(0.5f, quest.ExperiencePercent(playerLevel, capRewardToPlayerLevel: false), 0.001f);
        }

        [Test]
        public void Level49QuestRewardUsesLevel49To50Span()
        {
            const int playerLevel = 49;
            const long rewardXp = 4914350922;
            var quest = CreateQuest(rewardXp, creator: "Generator");

            float expectedPercent = (float)(rewardXp * 100.0 / GetExperienceSpan(playerLevel));

            ClassicAssert.AreEqual(10.11436f, quest.ExperiencePercent(playerLevel), 0.00001f);
            ClassicAssert.AreEqual(expectedPercent, quest.ExperiencePercent(playerLevel), 0.00001f);
        }

        private static long GetExperienceSpan(int level)
        {
            return GamePlayer.GetExperienceAmountForLevel(level) -
                GamePlayer.GetExperienceAmountForLevel(level - 1);
        }

        private static RewardQuestTemplate CreateQuest(long rewardXp, string creator, byte minLevel = 1, double rewardForLevelXp = 0, byte recommendedLevel = 0)
        {
            return new RewardQuestTemplate(new DBRewardQuest
            {
                ID = 1,
                Name = "Test Quest",
                StartObject = "{}",
                MinLevel = minLevel,
                MaxLevel = 50,
                RecommendedLevel = recommendedLevel,
                MaxCount = 1,
                RewardXP = rewardXp,
                RewardForLevelXP = rewardForLevelXp,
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
