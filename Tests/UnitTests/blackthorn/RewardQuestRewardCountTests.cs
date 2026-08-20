using DOL.Database;
using DOL.GS.Quests;

namespace Blackthorn.UnitTests;

public sealed class RewardQuestRewardCountTests
{
    private static DbItemTemplate Lumber(int maxCount = 5, int packSize = 1)
    {
        return new DbItemTemplate
        {
            Id_nb = "frontier_highland_lumber",
            Name = "Highland Lumber",
            MaxCount = maxCount,
            PackSize = packSize,
        };
    }

    private static List<DbItemTemplate> Resolve(DbItemTemplate template, int count)
    {
        List<DbItemTemplate> rewards = new();
        RewardQuestBase.AddRewardCount(rewards, template, count);
        return rewards;
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CountWithinOneStack_KeepsTheOriginalIdSoCurrencyLookupsStillMatch()
    {
        List<DbItemTemplate> rewards = Resolve(Lumber(), count: 5);

        DbItemTemplate only = Assert.Single(rewards);
        Assert.Equal("frontier_highland_lumber", only.Id_nb);
        Assert.Equal(5, only.PackSize);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CountAboveMaxCount_SplitsIntoWholeStacks()
    {
        // Ten lumber cannot be one stack: KeepReforgeService pins MaxCount to the carry cap of 5.
        List<DbItemTemplate> rewards = Resolve(Lumber(maxCount: 5), count: 10);

        Assert.Equal(2, rewards.Count);
        Assert.All(rewards, r => Assert.Equal("frontier_highland_lumber", r.Id_nb));
        Assert.All(rewards, r => Assert.Equal(5, r.PackSize));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnUnevenCount_LeavesTheRemainderInATrailingStack()
    {
        List<DbItemTemplate> rewards = Resolve(Lumber(maxCount: 5), count: 7);

        Assert.Equal(2, rewards.Count);
        Assert.Equal(5, rewards[0].PackSize);
        Assert.Equal(2, rewards[1].PackSize);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheTotalGrantedAlwaysMatchesTheRequestedCount()
    {
        List<DbItemTemplate> rewards = Resolve(Lumber(maxCount: 5), count: 8);

        int total = 0;
        foreach (DbItemTemplate reward in rewards)
            total += reward.PackSize;

        Assert.Equal(8, total);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EachStackBecomesAnInventoryItemOfTheRealItem()
    {
        // Identity comes from Id_nb, quantity from PackSize. That split is the whole fix.
        List<DbItemTemplate> rewards = Resolve(Lumber(maxCount: 5), count: 10);

        foreach (DbItemTemplate reward in rewards)
        {
            var item = new DbInventoryItem(reward);
            Assert.Equal("frontier_highland_lumber", item.ITemplate_Id);
            Assert.Equal(5, item.Count);
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SplittingDoesNotMutateTheCachedTemplate()
    {
        DbItemTemplate cached = Lumber();

        Resolve(cached, count: 10);

        Assert.Equal(1, cached.PackSize);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheClonesAreNeverWrittenBackToTheItemTemplateTable()
    {
        List<DbItemTemplate> rewards = Resolve(Lumber(), count: 10);

        Assert.All(rewards, r => Assert.False(r.AllowAdd));
        Assert.All(rewards, r => Assert.False(r.AllowDelete));
        Assert.All(rewards, r => Assert.False(r.IsPersisted));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0)]
    [InlineData(1)]
    public void CountOfZeroOrOne_LeavesTheTemplateAloneSoPackSizeStillApplies(int count)
    {
        DbItemTemplate packed = Lumber(maxCount: 20, packSize: 20);

        List<DbItemTemplate> rewards = Resolve(packed, count);

        Assert.Same(packed, Assert.Single(rewards));
        Assert.Equal(20, packed.PackSize);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ANonStackableItem_BecomesOneEntryPerItem()
    {
        List<DbItemTemplate> rewards = Resolve(Lumber(maxCount: 1), count: 3);

        Assert.Equal(3, rewards.Count);
        Assert.All(rewards, r => Assert.Equal(1, r.PackSize));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnAbsurdCount_IsTruncatedRatherThanFloodingTheRewardWindow()
    {
        List<DbItemTemplate> rewards = Resolve(Lumber(maxCount: 1), count: 500);

        Assert.Equal(RewardQuestBase.MaxRewardStacks, rewards.Count);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void NullTemplate_AddsNothing()
    {
        Assert.Empty(Resolve(null, count: 5));
    }
}
