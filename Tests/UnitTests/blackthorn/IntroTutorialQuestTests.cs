using System;
using System.IO;
using System.Linq;
using Blackthorn.GS.QuestDirector;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class IntroTutorialQuestTests
{
    [Theory]
    [InlineData("intro-downlevel-albion")]
    [InlineData("intro-downlevel-midgard")]
    [InlineData("intro-downlevel-hibernia")]
    [InlineData("intro-thidranki-albion")]
    [InlineData("intro-thidranki-midgard")]
    [InlineData("intro-thidranki-hibernia")]
    public void TutorialsPayEpicYellowExperience(string questId)
    {
        QuestDirectorDefinition definition = Load(questId);

        Assert.True(definition.Rewards.EpicExperience);
        Assert.True(QuestDirectorRewardCalculator.UsesEpicExperience(definition));
        Assert.Equal(20L * GameLiving.XPForLiving[20] * 2, QuestDirectorRewardCalculator.GetExperienceForLevel(definition, 20));
    }

    [Theory]
    [InlineData("intro-downlevel-albion")]
    [InlineData("intro-downlevel-midgard")]
    [InlineData("intro-downlevel-hibernia")]
    public void DownlevelTutorialStartsAtTwentyAndFightsTheCamp(string questId)
    {
        QuestDirectorDefinition definition = Load(questId);

        Assert.Equal(20, definition.MinLevel);
        string[] steps = definition.Steps.Select(step => step.Id).ToArray();
        Assert.Equal(new[] { "why", "grey", "worth", "downlevel", "hunt", "color", "challenge", "stop", "sync" }, steps);
        Assert.All(definition.Steps.Where(step => step.Id is "grey" or "hunt" or "challenge"),
            step => Assert.Contains(step.Objectives, objective => objective.Type == "kill" && objective.Match == "name"));
    }

    private static QuestDirectorDefinition Load(string questId)
    {
        string relative = Path.Combine("GameServer", "blackthorn", "director", "quest", "tutorials", questId + ".quest.xml");
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, relative)))
            directory = directory.Parent;
        return QuestDirectorXmlLoader.LoadFile(Path.Combine(directory?.FullName ?? throw new DirectoryNotFoundException("Could not find repository root."), relative));
    }
}
