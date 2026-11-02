using System;
using System.Collections.Generic;
using Blackthorn.GS;
using DOL.GS;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class EpicQuestExperienceRewardTests
{
    [Theory]
    [InlineData(20, 163840, 6553600)]
    [InlineData(40, 10485760, 838860800)]
    [InlineData(45, 20971520, 1887436800)]
    public void EpicRewardUsesLevelTimesYellowExperienceTimesTwo(
        int level, long yellowExperience, long expected)
    {
        Assert.Equal(expected, QuestDirectorRewardCalculator.CalculateEpicReward(
            level, yellowExperience, yellowsWorth: 2));
    }

    [Theory]
    [InlineData(0, 100, 2)]
    [InlineData(20, 0, 2)]
    [InlineData(20, 100, 0)]
    public void InvalidEpicRewardInputsProduceNoExperience(int level, long yellowExperience, int yellowsWorth)
    {
        Assert.Equal(0, QuestDirectorRewardCalculator.CalculateEpicReward(level, yellowExperience, yellowsWorth));
    }

    [Fact]
    public void EpicRewardFormulaReplacesAnXmlRewardOfZero()
    {
        QuestDirectorDefinition definition = new(
            DirectorVisibility.Live,
            "epic-test",
            1,
            "Epic test",
            "",
            "",
            1,
            50,
            1,
            "npc",
            Array.Empty<QuestDirectorItemDefinition>(),
            Array.Empty<QuestDirectorCondition>(),
            Array.Empty<QuestDirectorAction>(),
            Array.Empty<QuestDirectorAction>(),
            Array.Empty<QuestDirectorStep>(),
            new QuestDirectorRewards(0, 0, 0, 0, Array.Empty<QuestDirectorRewardItem>()),
            Array.Empty<QuestDirectorAction>(),
            new Dictionary<string, string>(),
            "quest/epic/test.quest.xml");

        Assert.Equal(
            6553600,
            QuestDirectorRewardCalculator.GetExperienceForLevel(definition, 20));
    }
}
