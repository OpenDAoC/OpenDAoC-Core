using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class RespecWindowPolicyTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(false, 24)]
    [InlineData(true, 48)]
    public void GetFreeWindowHours_UsesRealmLoyaltyBonus(bool isLoyalToCurrentRealm, int expected)
    {
        int actual = RespecWindowPolicy.GetFreeWindowHours(isLoyalToCurrentRealm);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(24, false, true)]
    [InlineData(24.01, false, false)]
    [InlineData(48, true, true)]
    [InlineData(48.01, true, false)]
    public void IsWithinFreeLevelRespecWindow_UsesTotalHours(double playedHours, bool isLoyalToCurrentRealm, bool expected)
    {
        bool actual = RespecWindowPolicy.IsWithinFreeLevelRespecWindow(playedHours * 60 * 60, isLoyalToCurrentRealm);

        Assert.Equal(expected, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void IsEligibleForFreeRespec_AllowsI50OutsideNormalWindow()
    {
        bool actual = RespecWindowPolicy.IsEligibleForFreeRespec(true, 100 * 60 * 60, false);

        Assert.True(actual);
    }
}
