using DOL.GS.Quests;

namespace Blackthorn.UnitTests;

public sealed class QuestRewardSelectionTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void OptionalRewardSelection_RequiresConfiguredChoiceCount()
    {
        Assert.False(PlayerRewardQuestProgress.HasValidOptionalRewardSelection(
            numOptionalRewardsChoice: 1,
            optionalRewardCount: 3,
            chosenRewards: Array.Empty<string>()));

        Assert.True(PlayerRewardQuestProgress.HasValidOptionalRewardSelection(
            numOptionalRewardsChoice: 1,
            optionalRewardCount: 3,
            chosenRewards: new[] { "reward_sword" }));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void OptionalRewardSelection_AllowsNoChoicesWhenNoneAreRequired()
    {
        Assert.True(PlayerRewardQuestProgress.HasValidOptionalRewardSelection(
            numOptionalRewardsChoice: 0,
            optionalRewardCount: 0,
            chosenRewards: null));

        Assert.False(PlayerRewardQuestProgress.HasValidOptionalRewardSelection(
            numOptionalRewardsChoice: 0,
            optionalRewardCount: 2,
            chosenRewards: new[] { "unexpected_reward" }));
    }
}
