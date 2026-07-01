using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class SpecSwapPolicyTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(false, 0, 2)]
    [InlineData(true, 1, 2)]
    [InlineData(true, 2, 2)]
    [InlineData(true, 3, 3)]
    [InlineData(true, 5, 3)]
    public void GetUnlockedSpecSlots_UnlocksThirdSlotAtLoyalistThree(bool isLoyalToCurrentRealm, int loyaltyTier, int expected)
    {
        int actual = SpecSwapPolicy.GetUnlockedSpecSlots(isLoyalToCurrentRealm, loyaltyTier);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 1)]
    [InlineData(1, 1, 0)]
    [InlineData(2, 1, 1)]
    [InlineData(2, 3, 0)]
    public void GetRemainingStoneSwaps_UsesInvestedCountAsDailyAllowance(int investedStoneCount, int usedStoneSwaps, int expected)
    {
        int actual = SpecSwapPolicy.GetRemainingStoneSwaps(investedStoneCount, usedStoneSwaps);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(1, false, 0, true)]
    [InlineData(2, false, 0, true)]
    [InlineData(3, false, 0, false)]
    [InlineData(3, true, 2, false)]
    [InlineData(3, true, 3, true)]
    public void IsSpecSlotUnlocked_RejectsLockedSlots(int specId, bool isLoyalToCurrentRealm, int loyaltyTier, bool expected)
    {
        bool actual = SpecSwapPolicy.IsSpecSlotUnlocked(specId, isLoyalToCurrentRealm, loyaltyTier);

        Assert.Equal(expected, actual);
    }
}
