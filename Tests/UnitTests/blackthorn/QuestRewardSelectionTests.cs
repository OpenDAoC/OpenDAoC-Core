using DOL.GS.Quests;

namespace Blackthorn.UnitTests;

public sealed class QuestRewardSelectionTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void OptionalRewardSelection_RequiresConfiguredChoiceCount()
    {
        Assert.False(DQRewardQ.HasValidOptionalRewardSelection(
            numOptionalRewardsChoice: 1,
            optionalRewardCount: 3,
            chosenRewards: Array.Empty<string>()));

        Assert.True(DQRewardQ.HasValidOptionalRewardSelection(
            numOptionalRewardsChoice: 1,
            optionalRewardCount: 3,
            chosenRewards: new[] { "reward_sword" }));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void OptionalRewardSelection_AllowsNoChoicesWhenNoneAreRequired()
    {
        Assert.True(DQRewardQ.HasValidOptionalRewardSelection(
            numOptionalRewardsChoice: 0,
            optionalRewardCount: 0,
            chosenRewards: null));

        Assert.False(DQRewardQ.HasValidOptionalRewardSelection(
            numOptionalRewardsChoice: 0,
            optionalRewardCount: 2,
            chosenRewards: new[] { "unexpected_reward" }));
    }
}
