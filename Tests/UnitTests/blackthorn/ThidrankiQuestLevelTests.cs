using Blackthorn.GS;
using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using QuestIndicatorBenchmark;

namespace Blackthorn.UnitTests;

public sealed class ThidrankiQuestLevelTests
{
    [Theory]
    [InlineData(10, 10, 10, true)]
    [InlineData(10, 5, 15, true)]
    [InlineData(10, 11, 20, false)]
    [InlineData(10, 1, 9, false)]
    [InlineData(10, 20, 24, false)]
    [InlineData(20, 20, 24, true)]
    public void ThidrankiOffersUseActualLevel(byte level, int min, int max, bool expected)
    {
        var player = new TestPlayer(level, EBolsterType.Thidranki, 24);
        var quest = QuestIndicatorFixture.Quest<PlayerRewardQuestProgress>();
        typeof(RewardQuestBase).GetField("m_minLevel",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(quest, min);
        typeof(RewardQuestBase).GetField("m_maxLevel",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(quest, max);
        QuestIndicatorFixture.Goal(quest, 1, 1);

        // BTMap's catalog and NPC qualification share this level policy.
        Assert.Equal(level, RewardQuestBase.GetQuestQualificationLevel(player));
        Assert.Equal(expected, quest.CheckQuestQualification(null!, player));
        Assert.Equal(24, player.LevelToUse);
    }

    [Theory]
    [InlineData(EBolsterType.None, 10)]
    [InlineData(EBolsterType.OldFrontiers, 50)]
    [InlineData(EBolsterType.DownLevel, 5)]
    [InlineData(EBolsterType.StaticEncounter, 30)]
    public void OtherModesKeepExistingQuestLevel(EBolsterType bolster, byte effectiveLevel)
    {
        var player = new TestPlayer(10, bolster, effectiveLevel);
        Assert.Equal(effectiveLevel, RewardQuestBase.GetQuestQualificationLevel(player));
    }

    private sealed class TestPlayer : BTPlayer
    {
        private readonly EBolsterType _bolster;
        private readonly byte _effectiveLevel;

        public TestPlayer(byte level, EBolsterType bolster, byte effectiveLevel) : base(new GameClient(null)
        {
            Account = new DbAccount { Name = "quest-level-test", PrivLevel = 1, Language = "EN", Characters = [] }
        }, new DbCoreCharacter { Name = "QuestLevelTest", Level = level, Class = (int)eCharacterClass.Armsman })
        {
            _bolster = bolster;
            _effectiveLevel = effectiveLevel;
        }

        public override EBolsterType BolsterType => _bolster;
        public override byte LevelToUse => _effectiveLevel;
    }
}
