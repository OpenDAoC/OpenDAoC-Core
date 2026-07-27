using DOL.Config;
using DOL.Database;
using DOL.GS.ServerRules;
using DOL.Logging;
using NUnit.Framework;
using NUnit.Framework.Legacy;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    internal sealed class DownlevelExperienceTests
    {
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            var logConfig = new FileInfo("./config/logconfig.xml");

            if (!logConfig.Exists)
                ResourceUtil.ExtractResource("logconfig.xml", logConfig.FullName);

            LoggerManager.Initialize(logConfig.FullName);
            GameLiving.LoadCalculators();
        }

        [Test]
        public void DownleveledPlayerGetsRealLevelYellowMobExperienceForTemporaryLevelYellowMob()
        {
            var downleveledPlayer = new ExperienceTestPlayer(realLevel: 40, bolsterType: EBolsterType.DownLevel, levelToUse: 20);
            var normalPlayer = new ExperienceTestPlayer(realLevel: 40, bolsterType: EBolsterType.None, levelToUse: 40);
            var yellowToDownleveledPlayer = new ExperienceTestNpc(level: 20);
            var yellowToNormalPlayer = new ExperienceTestNpc(level: 40);

            long downleveledMobExperience = AbstractServerRules.GetMobExperienceValueForGroupChallenge(
                downleveledPlayer.LevelToUse,
                downleveledPlayer,
                yellowToDownleveledPlayer,
                out ConColor downleveledConColor);

            long normalMobExperience = AbstractServerRules.GetMobExperienceValueForGroupChallenge(
                normalPlayer.LevelToUse,
                normalPlayer,
                yellowToNormalPlayer,
                out ConColor normalConColor);

            ClassicAssert.AreEqual(ConColor.Yellow, downleveledConColor);
            ClassicAssert.AreEqual(ConColor.Yellow, normalConColor);
            ClassicAssert.AreEqual(normalMobExperience, downleveledMobExperience);
            ClassicAssert.AreNotEqual(yellowToDownleveledPlayer.ExperienceValue, downleveledMobExperience);
        }

        [Test]
        public void DownlevelDoesNotUseUpwardBolsterOneXpFallbackProtection()
        {
            var downleveledPlayer = new ExperienceTestPlayer(realLevel: 40, bolsterType: EBolsterType.DownLevel, levelToUse: 20);

            ClassicAssert.IsTrue(AbstractServerRules.UsesBolsteredExperienceScaling(downleveledPlayer));
            ClassicAssert.IsFalse(AbstractServerRules.UsesBolsteredFallbackProtection(downleveledPlayer));
        }

        [Test]
        public void RepeatKillPenaltyStartsAfterThirtyKillsAndCapsAtEightyPercent()
        {
            ClassicAssert.AreEqual(0, DownlevelMobKillTracker.GetPenaltyPercentForKillCount(30));
            ClassicAssert.AreEqual(1, DownlevelMobKillTracker.GetPenaltyPercentForKillCount(31));
            ClassicAssert.AreEqual(79, DownlevelMobKillTracker.GetPenaltyPercentForKillCount(109));
            ClassicAssert.AreEqual(80, DownlevelMobKillTracker.GetPenaltyPercentForKillCount(110));
            ClassicAssert.AreEqual(80, DownlevelMobKillTracker.GetPenaltyPercentForKillCount(500));
        }

        [Test]
        public void RepeatKillTrackerCountsEachMonsterTypeSeparately()
        {
            var tracker = new DownlevelMobKillTracker();

            for (int i = 0; i < 30; i++)
                ClassicAssert.AreEqual(0, tracker.RecordKillAndGetPenaltyPercent("drakulv"));

            ClassicAssert.AreEqual(1, tracker.RecordKillAndGetPenaltyPercent("drakulv"));
            ClassicAssert.AreEqual(0, tracker.RecordKillAndGetPenaltyPercent("werewolf"));
        }

        [Test]
        public void RepeatKillTrackerUsesCaseInsensitiveMonsterKeys()
        {
            var tracker = new DownlevelMobKillTracker();

            for (int i = 0; i < 30; i++)
                tracker.RecordKillAndGetPenaltyPercent("Drakulv");

            ClassicAssert.AreEqual(1, tracker.RecordKillAndGetPenaltyPercent("drakulv"));
        }

        [Test]
        public void RepeatKillTrackerSerializesConcurrentKills()
        {
            var tracker = new DownlevelMobKillTracker();
            var penalties = new ConcurrentBag<int>();

            Parallel.For(0, 110, _ => penalties.Add(tracker.RecordKillAndGetPenaltyPercent("drakulv")));

            ClassicAssert.AreEqual(30, penalties.Count(penalty => penalty == 0));
            ClassicAssert.AreEqual(1, penalties.Count(penalty => penalty == 1));
            ClassicAssert.AreEqual(1, penalties.Count(penalty => penalty == 79));
            ClassicAssert.AreEqual(1, penalties.Count(penalty => penalty == 80));
        }

        [Test]
        public void RepeatKillPenaltyReducesExperienceByPenaltyPercent()
        {
            ClassicAssert.AreEqual(990, DownlevelMobKillTracker.ApplyPenalty(1000, 1));
            ClassicAssert.AreEqual(200, DownlevelMobKillTracker.ApplyPenalty(1000, 80));
            ClassicAssert.AreEqual(200, DownlevelMobKillTracker.ApplyPenalty(1000, 95));
        }

        [Test]
        public void ActiveDownlevelRequiresTemporaryLevelBelowRealLevel()
        {
            var downleveledPlayer = new ExperienceTestPlayer(realLevel: 40, bolsterType: EBolsterType.DownLevel, levelToUse: 20);
            var normalPlayer = new ExperienceTestPlayer(realLevel: 40, bolsterType: EBolsterType.None, levelToUse: 40);
            var staleDownlevelPlayer = new ExperienceTestPlayer(realLevel: 40, bolsterType: EBolsterType.DownLevel, levelToUse: 40);

            ClassicAssert.IsTrue(DownlevelMobKillTracker.IsPlayerActivelyDownleveled(downleveledPlayer));
            ClassicAssert.IsFalse(DownlevelMobKillTracker.IsPlayerActivelyDownleveled(normalPlayer));
            ClassicAssert.IsFalse(DownlevelMobKillTracker.IsPlayerActivelyDownleveled(staleDownlevelPlayer));
        }

        private sealed class ExperienceTestPlayer : GamePlayer
        {
            private readonly EBolsterType _bolsterType;
            private readonly byte _levelToUse;

            public ExperienceTestPlayer(byte realLevel, EBolsterType bolsterType, byte levelToUse)
                : base(CreateTestClient(), new DbCoreCharacter())
            {
                _bolsterType = bolsterType;
                _levelToUse = levelToUse;
                Level = realLevel;
                DownLevelTo = bolsterType is EBolsterType.DownLevel ? levelToUse : (byte)0;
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
                        Name = "downlevel-xp-test",
                        Password = "test",
                        Characters = []
                    }
                };
            }
        }

        private sealed class ExperienceTestNpc : GameNPC
        {
            public ExperienceTestNpc(byte level)
            {
                Level = level;
            }

            public override long ExperienceValue => GetExperienceValueForLevel(Level);

            public override long GetExperienceValueForLevel(int level)
            {
                return GameLiving.XPForLiving[level];
            }
        }
    }
}
