using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

public sealed class BotQuestExperienceTests
{
    [Fact]
    public void RewardAndKillXpCanMakeQuestingBetterThanHunting()
    {
        double quest = BotQuestExperience.PerMinute(1000, 200, 60, 0, 200);
        Assert.True(BotQuestExperience.PreferQuest(quest, 600));
        Assert.False(BotQuestExperience.PreferQuest(quest, 2000));
    }

    [Fact]
    public void LongTravelCanMakeTheSameRewardWorseThanHunting()
    {
        double nearby = BotQuestExperience.PerMinute(1000, 200, 60, 1000, 200);
        double distant = BotQuestExperience.PerMinute(1000, 200, 60, 200_000, 200);
        Assert.True(BotQuestExperience.PreferQuest(nearby, 600));
        Assert.False(BotQuestExperience.PreferQuest(distant, 600));
        Assert.False(BotQuestExperience.PreferQuest(0, 0));
    }

    [Fact]
    public void ABetterRewardCanBeatTheNearestQuestAndFinishingProgressHelps()
    {
        double small = BotQuestExperience.PerMinute(100, 0, 60, 0, 200);
        double bigger = BotQuestExperience.PerMinute(2000, 0, 60, 4000, 200);
        double nearlyDone = BotQuestExperience.PerMinute(2000, 0, 10, 0, 200);
        Assert.True(bigger > small);
        Assert.True(nearlyDone > bigger);
    }

    [Fact]
    public void ActualHuntingRateIncludesRestAndSharesXpAcrossMembers()
    {
        BotHuntingExperience rate = new();
        rate.Add(1200, 30_000, 30_000);
        rate.Add(0, 30_000, 60_000);
        Assert.Equal(1200, rate.PerMemberPerMinute(60_000, 1));
        Assert.Equal(600, rate.PerMemberPerMinute(60_000, 2));
        Assert.True(double.IsNaN(rate.PerMemberPerMinute(400_000, 2)));
    }

    [Fact]
    public void AnEmptyCampIsNotTreatedAsGoodHuntingOnceObserved()
    {
        BotHuntingExperience rate = new();
        Assert.True(double.IsNaN(rate.PerMemberPerMinute(0, 1)));
        rate.Add(0, 30_000, 30_000);
        Assert.Equal(0, rate.PerMemberPerMinute(30_000, 1));
        Assert.True(BotQuestExperience.PreferQuest(50, rate.PerMemberPerMinute(30_000, 1)));
    }
}
