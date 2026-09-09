using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class SpecSwapPolicyTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(5, 3)]
    public void GetUnlockedSpecSlots_OpensTheThirdSlotAtTheSecondStandingStep(int standingTier, int expected)
    {
        int actual = SpecSwapPolicy.GetUnlockedSpecSlots(standingTier);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(1, 0, true)]
    [InlineData(2, 0, true)]
    [InlineData(2, 1, true)]
    [InlineData(3, 1, false)]
    [InlineData(3, 2, true)]
    [InlineData(4, 2, false)]
    [InlineData(0, 2, false)]
    public void IsSpecSlotUnlocked_RejectsLockedSlots(int specId, int standingTier, bool expected)
    {
        bool actual = SpecSwapPolicy.IsSpecSlotUnlocked(specId, standingTier);

        Assert.Equal(expected, actual);
    }
}
