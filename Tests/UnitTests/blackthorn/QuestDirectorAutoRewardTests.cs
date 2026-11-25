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
        // Per unit: the larger of 1.5 mobs (150) and 1.25% of the level (1,250); cap 60% of the level at level 5,
        // scaled by how much of the quest is fighting.
        long cap = (long)(LevelSpan * 0.60 * QuestDirectorRewardCalculator.FightCapShare(result.FightUnits));
        long expected = Math.Min((long)(units * (result.Group ? QuestDirectorRewardCalculator.GroupMultiplier : 1) * 1_250), cap);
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
        Assert.Equal(result.FightUnits, quest.Rewards.AutoFightUnits);
        Assert.True(quest.Rewards.AutoFightUnits > 0);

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
        Assert.Equal(40_000, QuestDirectorRewardCalculator.PriceExperience(1_000, 6, 30, _ => MobExperience, _ => LevelSpan));
        Assert.Equal(60_000, QuestDirectorRewardCalculator.PriceExperience(1_000, 6, 10, _ => MobExperience, _ => LevelSpan));
        Assert.Equal(20_000, QuestDirectorRewardCalculator.PriceExperience(1_000, 0, 30, _ => MobExperience, _ => LevelSpan));
        Assert.Equal(30_000, QuestDirectorRewardCalculator.PriceExperience(1_000, 3, 30, _ => MobExperience, _ => LevelSpan));
        Assert.Equal(6_250, QuestDirectorRewardCalculator.PriceExperience(5, 0, 30, _ => MobExperience, _ => LevelSpan));
        Assert.Equal(0, QuestDirectorRewardCalculator.PriceExperience(0, 6, 30, _ => MobExperience, _ => LevelSpan));
    }

    [Theory]
    [InlineData(0, 0.5)]
    [InlineData(3, 0.75)]
    [InlineData(6, 1.0)]
    [InlineData(20, 1.0)]
    public void FightingSetsTheShareOfTheCap(double fightUnits, double expected)
    {
        Assert.Equal(expected, QuestDirectorRewardCalculator.FightCapShare(fightUnits), 6);
    }

    [Fact]
    public void TalkOnlyQuestGetsHalfTheCapAndAnOptionalFightIsNotAGroupFight()
    {
        // Sea Folk's Toll: talking and deliveries only, plus "pay the toll or kill the Castellan".
        QuestDirectorDefinition quest = Load("lore-hib", "lore-hib-04-sea-folks-toll");
        QuestDirectorRewardCalculator.Result result = QuestDirectorRewardCalculator.Calculate(
            quest,
            (idOrName, _) => new QuestDirectorRewardCalculator.Target(idOrName,
                idOrName == "Koalinth Castellan" ? quest.MinLevel + 6 : quest.MinLevel,
                idOrName == "Koalinth Castellan", 1, 0, 0, 0, Array.Empty<(string, int)>()),
            _ => MobExperience,
            _ => LevelSpan,
            moneyDrop: 1);

        Assert.Equal(0, result.FightUnits);
        Assert.False(result.Group);
        Assert.Equal(result.WorkUnits + result.TravelUnits, result.Units, 6);
        Assert.Equal(Math.Min((long)(result.Units * 1_250), (long)(LevelSpan * 0.40 * 0.5)), result.Experience);
        Assert.Equal((long)(LevelSpan * 0.40 * 0.5),
            QuestDirectorRewardCalculator.PriceExperience(100, result.FightUnits, quest.MinLevel, _ => MobExperience, _ => LevelSpan));
    }

    [Fact]
    public void TravelIsTheTravelPlannersTimeBetweenSteps()
    {
        QuestDirectorDefinition quest = Load("tales/hib", "tale-hib-05-drakes-over-caille");
        int legs = 0;
        QuestDirectorRewardCalculator.Result result = QuestDirectorRewardCalculator.Calculate(
            quest,
            (idOrName, _) => new QuestDirectorRewardCalculator.Target(idOrName, quest.MinLevel, false, 1, 201, 1000, 1000,
                Array.Empty<(string, int)>(), 3),
            _ => MobExperience,
            _ => LevelSpan,
            moneyDrop: 1,
            travelTime: (from, to, realm) =>
            {
                Assert.Equal(3, realm);
                legs++;
                return 90; // two units a leg
            });

        Assert.True(legs > 0);
        Assert.Equal(legs * 90 / QuestDirectorRewardCalculator.TravelSecondsPerUnit, result.TravelUnits, 6);
    }

    [Fact]
    public void StepsAddUpToTheTotals()
    {
        QuestDirectorDefinition quest = Load("tales/hib", "tale-hib-05-drakes-over-caille");
        QuestDirectorRewardCalculator.Result result = QuestDirectorRewardCalculator.Calculate(
            quest,
            (idOrName, _) => new QuestDirectorRewardCalculator.Target(idOrName, quest.MinLevel, false, 1, 201, 1000, 1000,
                Array.Empty<(string, int)>(), 3),
            _ => MobExperience,
            _ => LevelSpan,
            moneyDrop: 1,
            travelTime: (_, _, _) => 90);

        Assert.Equal(quest.Steps.Count + 1, result.Steps.Count); // every step, then the walk back to the giver
        Assert.Equal("return-to-giver", result.Steps[^1].StepId);
        Assert.Equal(result.WorkUnits, result.Steps.Sum(step => step.Units), 6);
        Assert.Equal(result.FightUnits, result.Steps.Sum(step => step.FightUnits), 6);
        Assert.Equal(result.TravelUnits, result.Steps.Sum(step => step.TravelUnits), 6);
        Assert.Equal(result.TravelSeconds, result.Steps.Sum(step => step.TravelSeconds), 6);
        Assert.Equal(quest.MinLevel, result.Level);
        Assert.Equal(0.40 * QuestDirectorRewardCalculator.FightCapShare(result.FightUnits), result.CapShare, 6);
    }

    [Fact]
    public void ExperienceByLevelCoversTheAutoWindow()
    {
        QuestDirectorDefinition quest = Load("tales/alb", "tale-alb-06-the-patrol-in-tepoks-mine");
        quest = quest with { Rewards = QuestDirectorRewardCalculator.Apply(quest, Calculate(quest)) };

        var levels = QuestDirectorRewardCalculator.ExperienceByLevel(quest);

        Assert.Equal(Enumerable.Range(quest.MinLevel, QuestDirectorRewardCalculator.AutoLevelWindow + 1), levels.Select(level => level.Level));
        Assert.All(levels, level => Assert.Equal(QuestDirectorRewardCalculator.GetExperienceForLevel(quest, level.Level), level.Experience));
        Assert.All(levels, level => Assert.InRange(level.ShareOfLevel, 0.0001, 0.40 + 1e-9));
    }

    [Fact]
    public void ALegWithNoRouteCountsThreeUnitsAndALongOneIsCapped()
    {
        QuestDirectorDefinition quest = Load("tales/hib", "tale-hib-05-drakes-over-caille");
        QuestDirectorRewardCalculator.Target Place(string id, bool _) => new(id, quest.MinLevel, false, 1, 201, 1000, 1000, Array.Empty<(string, int)>(), 3);
        QuestDirectorRewardCalculator.Result none = QuestDirectorRewardCalculator.Calculate(quest, Place, _ => MobExperience, _ => LevelSpan, 1, (_, _, _) => null);
        QuestDirectorRewardCalculator.Result far = QuestDirectorRewardCalculator.Calculate(quest, Place, _ => MobExperience, _ => LevelSpan, 1, (_, _, _) => 3_600);

        Assert.Equal(0, none.TravelUnits % 3, 6);
        Assert.True(none.TravelUnits > 0);
        Assert.Equal(far.TravelUnits / (600 / QuestDirectorRewardCalculator.TravelSecondsPerUnit), none.TravelUnits / 3, 6);
    }

    [Theory]
    [InlineData(1, 0.60)]
    [InlineData(15, 0.60)]
    [InlineData(16, 0.56)]
    [InlineData(18, 0.48)]
    [InlineData(19, 0.44)]
    [InlineData(20, 0.40)]
    [InlineData(45, 0.40)]
    public void LowLevelCapSlidesFromSixtyToFortyPercent(int level, double expected)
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
