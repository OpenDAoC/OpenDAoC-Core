using DOL.GS.ServerRules;

namespace Blackthorn.UnitTests;

public sealed class GroupExperienceScalingTests
{
    [Theory]
    [InlineData(1, 1.00)]
    [InlineData(2, 0.82)]
    [InlineData(3, 0.73)]
    [InlineData(4, 0.64)]
    [InlineData(5, 0.55)]
    [InlineData(6, 0.46)]
    [InlineData(7, 0.37)]
    [InlineData(8, 0.28)]
    [Trait("Category", "Unit")]
    public void GetFactor_UsesNinePercentGroupCurve(int eligiblePlayers, double expected)
    {
        double actual = GroupExperienceScaling.GetFactor(eligiblePlayers, configuredFactors: null);

        Assert.Equal(expected, actual, precision: 10);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Scale_FullGroupReceivesTwentyEightPercentPerPlayer()
    {
        long actual = GroupExperienceScaling.Scale(100_000_000, 8, configuredFactors: null);

        Assert.Equal(28_000_000, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Scale_SoloDoesNotReduceBaseExperience()
    {
        long actual = GroupExperienceScaling.Scale(18_258_769, 1, configuredFactors: null);

        Assert.Equal(18_258_769, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetFactor_CustomConfigurationOverridesDefaults()
    {
        double[] configured = { 1.0, 0.8, 0.7, 0.6, 0.5, 0.4, 0.3, 0.2 };

        Assert.Equal(0.2, GroupExperienceScaling.GetFactor(8, configured), precision: 10);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetFactor_MoreThanEightContributorsFallsBackToClassicDivision()
    {
        Assert.Equal(0.1, GroupExperienceScaling.GetFactor(10, configuredFactors: null), precision: 10);
    }
}
