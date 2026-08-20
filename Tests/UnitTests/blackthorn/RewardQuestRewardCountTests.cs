using DOL.Database;
using DOL.GS.Quests;

namespace Blackthorn.UnitTests;

public sealed class RewardQuestRewardCountTests
{
    private static DbItemTemplate Fiber(int maxCount = 5, int packSize = 1)
    {
        return new DbItemTemplate
        {
            Id_nb = "frontier_verdant_fiber",
            Name = "Verdant Fiber",
            MaxCount = maxCount,
            PackSize = packSize,
        };
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CountOfFive_KeepsTheOriginalIdSoCurrencyLookupsStillMatch()
    {
        DbItemTemplate stacked = RewardQuestBase.ApplyRewardCount(Fiber(), count: 5);

        Assert.Equal("frontier_verdant_fiber", stacked.Id_nb);
        Assert.Equal(5, stacked.PackSize);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CountOfFive_ProducesAnInventoryItemStackOfFive()
    {
        // The whole point: identity comes from Id_nb, quantity from PackSize.
        DbItemTemplate stacked = RewardQuestBase.ApplyRewardCount(Fiber(), count: 5);
        var item = new DbInventoryItem(stacked);

        Assert.Equal("frontier_verdant_fiber", item.ITemplate_Id);
        Assert.Equal(5, item.Count);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CloningDoesNotMutateTheCachedTemplate()
    {
        DbItemTemplate cached = Fiber();

        RewardQuestBase.ApplyRewardCount(cached, count: 5);

        Assert.Equal(1, cached.PackSize);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheCloneIsNeverWrittenBackToTheItemTemplateTable()
    {
        DbItemTemplate stacked = RewardQuestBase.ApplyRewardCount(Fiber(), count: 5);

        Assert.False(stacked.AllowAdd);
        Assert.False(stacked.AllowDelete);
        Assert.False(stacked.IsPersisted);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0)]
    [InlineData(1)]
    public void CountOfZeroOrOne_LeavesTheTemplateAloneSoPackSizeStillApplies(int count)
    {
        DbItemTemplate packed = Fiber(maxCount: 20, packSize: 20);

        DbItemTemplate resolved = RewardQuestBase.ApplyRewardCount(packed, count);

        Assert.Same(packed, resolved);
        Assert.Equal(20, resolved.PackSize);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CountAboveMaxCount_IsRefusedRatherThanClamped()
    {
        // A stack larger than MaxCount is not a valid inventory item, so granting one is worse
        // than granting a single item and logging.
        DbItemTemplate resolved = RewardQuestBase.ApplyRewardCount(Fiber(maxCount: 5), count: 10);

        Assert.Same(Fiber(maxCount: 5).Id_nb, resolved.Id_nb);
        Assert.Equal(1, resolved.PackSize);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void NullTemplate_IsPassedThrough()
    {
        Assert.Null(RewardQuestBase.ApplyRewardCount(null, count: 5));
    }
}
