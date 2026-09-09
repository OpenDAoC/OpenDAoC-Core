using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class RespecWindowPolicyTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(23.99, true)]
    [InlineData(24, true)]
    [InlineData(24.01, false)]
    public void IsWithinFreeLevelRespecWindow_UsesTotalHours(double playedHours, bool expected)
    {
        bool actual = RespecWindowPolicy.IsWithinFreeLevelRespecWindow(playedHours * 60 * 60);

        Assert.Equal(expected, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void IsEligibleForFreeRespec_AllowsI50OutsideNormalWindow()
    {
        bool actual = RespecWindowPolicy.IsEligibleForFreeRespec(true, 100 * 60 * 60);

        Assert.True(actual);
    }
}
