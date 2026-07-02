using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class SpecSwapPolicyTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, false, 2)]
    [InlineData(1, false, 2)]
    [InlineData(1, true, 3)]
    [InlineData(2, false, 2)]
    [InlineData(2, true, 3)]
    [InlineData(5, true, 3)]
    public void GetUnlockedSpecSlots_UsesBaseSlotsAndRealmLoyalty(int investedStoneCount, bool isLoyalToCurrentRealm, int expected)
    {
        int actual = SpecSwapPolicy.GetUnlockedSpecSlots(investedStoneCount, isLoyalToCurrentRealm);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(1, false, 0, true)]
    [InlineData(2, false, 0, true)]
    [InlineData(2, false, 1, true)]
    [InlineData(3, false, 2, false)]
    [InlineData(3, true, 0, true)]
    [InlineData(3, true, 1, true)]
    [InlineData(3, true, 2, true)]
    public void IsSpecSlotUnlocked_RejectsLockedSlots(int specId, bool isLoyalToCurrentRealm, int investedStoneCount, bool expected)
    {
        bool actual = SpecSwapPolicy.IsSpecSlotUnlocked(specId, investedStoneCount, isLoyalToCurrentRealm);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 2)]
    public void GetRequiredStoneCountForFreeSwap_ReturnsFeeWaiverCost(int specId, int expected)
    {
        int actual = SpecSwapPolicy.GetRequiredStoneCountForFreeSwap(specId);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(1, 0, false, true)]
    [InlineData(2, 0, false, false)]
    [InlineData(2, 0, true, true)]
    [InlineData(2, 1, false, true)]
    [InlineData(3, 1, false, false)]
    [InlineData(3, 1, true, true)]
    [InlineData(3, 2, false, true)]
    [InlineData(4, 2, true, false)]
    public void IsSpecSwapFeeWaived_UsesFreeRespecWindowOrOneStonePerPaidSlot(int specId, int investedStoneCount, bool hasFreeRespecEligibility, bool expected)
    {
        bool actual = SpecSwapPolicy.IsSpecSwapFeeWaived(specId, investedStoneCount, hasFreeRespecEligibility);

        Assert.Equal(expected, actual);
    }
}
