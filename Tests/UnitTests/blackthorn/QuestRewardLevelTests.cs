using Blackthorn.GS;

namespace Blackthorn.UnitTests;

public sealed class QuestRewardLevelTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(19)]
    [InlineData(22)]
    [InlineData(25)]
    public void RewardWithinThreeLevelsOfRecommendedLevelIsEligible(int itemLevel)
    {
        Assert.True(QuestGenBase.IsQuestRewardLevelEligible(itemLevel, rewardLevel: 22));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(16)]
    [InlineData(18)]
    [InlineData(26)]
    public void RewardOutsideThreeLevelsOfRecommendedLevelIsRejected(int itemLevel)
    {
        Assert.False(QuestGenBase.IsQuestRewardLevelEligible(itemLevel, rewardLevel: 22));
    }
}
