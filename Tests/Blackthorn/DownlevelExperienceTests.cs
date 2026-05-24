using DOL.Config;
using DOL.Database;
using DOL.GS.ServerRules;
using DOL.Logging;
using NUnit.Framework;
using NUnit.Framework.Legacy;
using System.IO;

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
                downleveledPlayer,
                downleveledPlayer,
                yellowToDownleveledPlayer,
                out ConColor downleveledConColor);

            long normalMobExperience = AbstractServerRules.GetMobExperienceValueForGroupChallenge(
                normalPlayer,
                normalPlayer,
                yellowToNormalPlayer,
                out ConColor normalConColor);

            ClassicAssert.AreEqual(ConColor.YELLOW, downleveledConColor);
            ClassicAssert.AreEqual(ConColor.YELLOW, normalConColor);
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
