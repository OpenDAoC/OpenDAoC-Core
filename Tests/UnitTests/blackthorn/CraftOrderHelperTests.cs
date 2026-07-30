using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class CraftOrderHelperTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void ItemMatchesOrderStats_EquipmentRequest_EnforcesMinimumQuality()
    {
        const string stats = """{"craftedItem":{"minQuality":99}}""";

        Assert.False(CraftOrderHelper.ItemMatchesOrderStats(new DbInventoryItem { Quality = 98 }, stats));
        Assert.True(CraftOrderHelper.ItemMatchesOrderStats(new DbInventoryItem { Quality = 99 }, stats));
    }

    [Theory]
    [InlineData("{}", false, eCraftingSkill.NoCrafting)]
    [InlineData("{\"requiredCraftSkill\":1}", true, eCraftingSkill.WeaponCrafting)]
    [InlineData("{\"requiredCraftSkill\":999}", false, eCraftingSkill.NoCrafting)]
    [InlineData("not json", false, eCraftingSkill.NoCrafting)]
    public void TryGetRequiredCraftSkill_ParsesOnlyValidSkills(string stats, bool expected, eCraftingSkill expectedSkill)
    {
        Assert.Equal(expected, CraftOrderHelper.TryGetRequiredCraftSkill(stats, out eCraftingSkill actual));
        Assert.Equal(expectedSkill, actual);
    }

    [Fact]
    public void IsVisibleForCraftSkill_KeepsLegacyOrdersAndFiltersTaggedOrders()
    {
        Assert.True(CraftOrderHelper.IsVisibleForCraftSkill("{}", eCraftingSkill.Tailoring));
        Assert.True(CraftOrderHelper.IsVisibleForCraftSkill("{\"requiredCraftSkill\":1}", eCraftingSkill.WeaponCrafting));
        Assert.False(CraftOrderHelper.IsVisibleForCraftSkill("{\"requiredCraftSkill\":1}", eCraftingSkill.Tailoring));
    }

    private static readonly DateTime Now = new(2026, 7, 27, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 23 * 60)]
    [InlineData(1, 22 * 60)]
    [InlineData(22, 60)]
    [InlineData(23, 0)]
    [InlineData(72, 0)]
    public void GetCancelLockoutMinutesRemaining_CountsDownFromAssignment(int hoursSinceAssignment, int expected)
    {
        var order = new DbCraftOrder
        {
            Status = CraftOrderHelper.StatusAssigned,
            AssignedAt = Now.AddHours(-hoursSinceAssignment),
        };

        Assert.Equal(expected, CraftOrderHelper.GetCancelLockoutMinutesRemaining(order, Now));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetCancelLockoutMinutesRemaining_RoundsPartialMinutesUp()
    {
        var order = new DbCraftOrder
        {
            Status = CraftOrderHelper.StatusAssigned,
            AssignedAt = Now.AddHours(-22).AddSeconds(-30),
        };

        Assert.Equal(60, CraftOrderHelper.GetCancelLockoutMinutesRemaining(order, Now));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetCancelLockoutMinutesRemaining_AssignedWithNoTimestampIsNotLockedOut()
    {
        var order = new DbCraftOrder
        {
            Status = CraftOrderHelper.StatusAssigned,
            AssignedAt = DateTime.MinValue,
        };

        Assert.Equal(0, CraftOrderHelper.GetCancelLockoutMinutesRemaining(order, DateTime.UtcNow));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetCancelLockoutMinutesRemaining_BiddingLockoutNeverExceedsAnHour()
    {
        var order = new DbCraftOrder
        {
            Status = CraftOrderHelper.StatusOpen,
            CreatedAt = Now.AddMinutes(-32),
        };

        Assert.Equal(28, CraftOrderHelper.GetCancelLockoutMinutesRemaining(order, Now));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(CraftOrderHelper.StatusOpen)]
    [InlineData(CraftOrderHelper.StatusBidsFull)]
    public void GetCancelLockoutRemaining_BiddingOrdersCountDownFromPlacement(string status)
    {
        var justPlaced = new DbCraftOrder { Status = status, CreatedAt = Now.AddMinutes(-20) };
        var anHourOld = new DbCraftOrder { Status = status, CreatedAt = Now.AddMinutes(-60) };

        Assert.Equal(TimeSpan.FromMinutes(40), CraftOrderHelper.GetCancelLockoutRemaining(justPlaced, Now));
        Assert.Equal(TimeSpan.Zero, CraftOrderHelper.GetCancelLockoutRemaining(anHourOld, Now));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(CraftOrderHelper.StatusFulfilled)]
    [InlineData(CraftOrderHelper.StatusCancelled)]
    public void GetCancelLockoutRemaining_TerminalStatesAreNotLockedOut(string status)
    {
        var order = new DbCraftOrder { Status = status, CreatedAt = Now, AssignedAt = Now };

        Assert.Equal(TimeSpan.Zero, CraftOrderHelper.GetCancelLockoutRemaining(order, Now));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(28, "28 minutes")]
    [InlineData(1, "1 minute")]
    [InlineData(60, "1 hour")]
    [InlineData(88, "1 hour 28 minutes")]
    [InlineData(23 * 60, "23 hours")]
    [InlineData(22 * 60 + 5, "22 hours 5 minutes")]
    public void FormatCancelLockout_SplitsMinutesIntoHoursPlusRemainder(int totalMinutes, string expected)
    {
        Assert.Equal(expected, CraftOrderHelper.FormatCancelLockout(totalMinutes));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, CraftOrderHelper.StatusOpen)]
    [InlineData(2, CraftOrderHelper.StatusOpen)]
    [InlineData(3, CraftOrderHelper.StatusBidsFull)]
    public void SyncBiddingStatus_LocksAtMaxBidsAndReopensWhenASlotFrees(int bidCount, string expected)
    {
        var order = new DbCraftOrder { Status = CraftOrderHelper.StatusOpen };

        CraftOrderHelper.SyncBiddingStatus(order, bidCount);

        Assert.Equal(expected, order.Status);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SyncBiddingStatus_DecliningOneBidReopensALockedOrder()
    {
        var order = new DbCraftOrder { Status = CraftOrderHelper.StatusOpen };

        CraftOrderHelper.SyncBiddingStatus(order, CraftOrderHelper.MaxBidsPerOrder);
        Assert.Equal(CraftOrderHelper.StatusBidsFull, order.Status);

        CraftOrderHelper.SyncBiddingStatus(order, CraftOrderHelper.MaxBidsPerOrder - 1);
        Assert.Equal(CraftOrderHelper.StatusOpen, order.Status);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(CraftOrderHelper.StatusAssigned)]
    [InlineData(CraftOrderHelper.StatusFulfilled)]
    [InlineData(CraftOrderHelper.StatusCancelled)]
    public void SyncBiddingStatus_LeavesNonBiddingStatesAlone(string status)
    {
        var order = new DbCraftOrder { Status = status };

        CraftOrderHelper.SyncBiddingStatus(order, 0);

        Assert.Equal(status, order.Status);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(CraftOrderHelper.StatusOpen, true)]
    [InlineData(CraftOrderHelper.StatusBidsFull, true)]
    [InlineData(CraftOrderHelper.StatusAssigned, false)]
    [InlineData(CraftOrderHelper.StatusFulfilled, false)]
    [InlineData(CraftOrderHelper.StatusCancelled, false)]
    public void IsBidding_CoversBothBiddingStates(string status, bool expected)
    {
        Assert.Equal(expected, CraftOrderHelper.IsBidding(new DbCraftOrder { Status = status }));
    }
}
