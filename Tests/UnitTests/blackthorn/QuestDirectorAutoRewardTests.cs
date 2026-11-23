using System;
using System.IO;
using System.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class QuestDirectorAutoRewardTests
{
    private const long MobExperience = 100;
    private const long LevelSpan = 100_000;

    [Theory]
    [InlineData(10, 10, 1.0)]
    [InlineData(15, 10, 1.6)]
    [InlineData(5, 10, 0.4)]
    [InlineData(40, 10, 2.5)]
    public void KillLevelFactorIsClamped(int targetLevel, int questLevel, double expected)
    {
        Assert.Equal(expected, QuestDirectorRewardCalculator.LevelFactor(targetLevel, questLevel), 6);
    }

    [Fact]
    public void AutoAttributesAreParsedAndLeaveTheAmountsToTheCalculator()
    {
        QuestDirectorDefinition quest = Load("lore-alb", "lore-alb-01-herald-falls-silent");

        Assert.True(quest.Rewards.AutoExperience);
        Assert.True(quest.Rewards.AutoMoney);
        Assert.False(quest.Rewards.EpicExperience);
        Assert.Equal(0, quest.Rewards.Experience);
        Assert.Equal(0, quest.Rewards.Money);
        Assert.False(QuestDirectorRewardCalculator.UsesEpicExperience(quest));
    }

    [Fact]
    public void CalculatedRewardsArePricedAtMinLevelAndCapped()
    {
        QuestDirectorDefinition quest = Load("lore-alb", "lore-alb-01-herald-falls-silent");

        QuestDirectorRewardCalculator.Result result = Calculate(quest);
        QuestDirectorRewards rewards = QuestDirectorRewardCalculator.Apply(quest, result);

        double units = result.WorkUnits + result.TravelUnits;
        Assert.True(units > 0);
        // Per unit: the larger of 4 mobs (400) and 1% of the level (1,000); cap 80% of the level at level 5.
        long expected = Math.Min((long)(units * (result.Group ? QuestDirectorRewardCalculator.GroupMultiplier : 1) * 1_000), 80_000);
        Assert.Equal(expected, result.Experience);
        Assert.Equal(result.Experience, rewards.Experience);
        Assert.True(rewards.Money > 0);
        Assert.True(rewards.AutoExperience && rewards.AutoMoney);
    }

    [Theory]
    [InlineData(28, 20, 28)]
    [InlineData(28, 28, 28)]
    [InlineData(28, 31, 31)]
    [InlineData(28, 32, 32)]
    [InlineData(28, 40, 32)]
    [InlineData(48, 50, 50)]
    public void AutoExperienceIsPricedAtThePlayersLevelWithinTheWindow(int minLevel, int playerLevel, int expected)
    {
        Assert.Equal(expected, QuestDirectorRewardCalculator.AutoPriceLevel(minLevel, playerLevel));
    }

    [Fact]
    public void AutoExperienceFollowsThePlayersLevel()
    {
        QuestDirectorDefinition quest = Load("tales/alb", "tale-alb-06-the-patrol-in-tepoks-mine");
        QuestDirectorRewardCalculator.Result result = Calculate(quest);
        quest = quest with { Rewards = QuestDirectorRewardCalculator.Apply(quest, result) };

        Assert.True(QuestDirectorRewardCalculator.UsesAutoExperience(quest));
        Assert.False(QuestDirectorRewardCalculator.UsesEpicExperience(quest));
        Assert.Equal(result.Units, quest.Rewards.AutoUnits);

        long atMin = QuestDirectorRewardCalculator.GetExperienceForLevel(quest, quest.MinLevel);
        long threeOver = QuestDirectorRewardCalculator.GetExperienceForLevel(quest, quest.MinLevel + 3);
        long windowTop = QuestDirectorRewardCalculator.GetExperienceForLevel(quest, quest.MinLevel + QuestDirectorRewardCalculator.AutoLevelWindow);
        Assert.True(atMin > 0);
        Assert.True(threeOver > atMin);
        Assert.Equal(windowTop, QuestDirectorRewardCalculator.GetExperienceForLevel(quest, 50));
        Assert.Equal(atMin, QuestDirectorRewardCalculator.GetExperienceForLevel(quest, 1));
    }

    [Fact]
    public void PricedExperienceIsCappedAtTheLevelShare()
    {
        Assert.Equal(40_000, QuestDirectorRewardCalculator.PriceExperience(1_000, 30, _ => MobExperience, _ => LevelSpan));
        Assert.Equal(80_000, QuestDirectorRewardCalculator.PriceExperience(1_000, 10, _ => MobExperience, _ => LevelSpan));
        Assert.Equal(5_000, QuestDirectorRewardCalculator.PriceExperience(5, 30, _ => MobExperience, _ => LevelSpan));
        Assert.Equal(0, QuestDirectorRewardCalculator.PriceExperience(0, 30, _ => MobExperience, _ => LevelSpan));
    }

    [Theory]
    [InlineData(1, 0.80)]
    [InlineData(15, 0.80)]
    [InlineData(16, 0.72)]
    [InlineData(18, 0.56)]
    [InlineData(19, 0.48)]
    [InlineData(20, 0.40)]
    [InlineData(45, 0.40)]
    public void LowLevelCapSlidesFromEightyToFortyPercent(int level, double expected)
    {
        Assert.Equal(expected, QuestDirectorRewardCalculator.MaxShareOfLevelAt(level), 6);
    }

    [Fact]
    public void FixedAmountsAreNotOverwritten()
    {
        QuestDirectorDefinition quest = Load("lore-alb", "lore-alb-01-herald-falls-silent");
        quest = quest with { Rewards = quest.Rewards with { Experience = 123, AutoExperience = false } };

        QuestDirectorRewards rewards = QuestDirectorRewardCalculator.Apply(quest, Calculate(quest));

        Assert.Equal(123, rewards.Experience);
        Assert.Equal(0, rewards.AutoUnits);
        Assert.True(rewards.Money > 0);
    }

    [Fact]
    public void EveryRealmChroniclesQuestUsesAutoRewards()
    {
        string root = RepositoryRoot();
        string[] files = new[] { "lore-alb", "lore-mid", "lore-hib" }
            .SelectMany(folder => Directory.GetFiles(Path.Combine(root, "GameServer", "blackthorn", "director", "quest", folder), "*.quest.xml"))
            .ToArray();

        Assert.Equal(30, files.Length);
        Assert.All(files, file =>
        {
            QuestDirectorDefinition quest = QuestDirectorXmlLoader.LoadFile(file);
            Assert.True(quest.Rewards.AutoExperience, file);
            Assert.True(quest.Rewards.AutoMoney, file);
            Assert.True(Calculate(quest).Experience > 0, file);
        });
    }

    private static QuestDirectorRewardCalculator.Result Calculate(QuestDirectorDefinition quest) =>
        QuestDirectorRewardCalculator.Calculate(
            quest,
            (idOrName, _) => new QuestDirectorRewardCalculator.Target(idOrName, quest.MinLevel, false, 1, 0, 0, 0,
                Array.Empty<(string, int)>()),
            _ => MobExperience,
            _ => LevelSpan,
            moneyDrop: 1);

    private static QuestDirectorDefinition Load(string folder, string name) =>
        QuestDirectorXmlLoader.LoadFile(Path.Combine(RepositoryRoot(), "GameServer", "blackthorn", "director", "quest", folder, name + ".quest.xml"));

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Could not find repository root.");
    }
}
