using DOL.GS;
using Xunit;

namespace UnitTests.Blackthorn;

public sealed class LevelExperienceRewardCalculatorTests
{
    [Fact]
    public void Apply_ReturnsFullRewardBeforeTaperStarts()
    {
        long reward = LevelExperienceRewardCalculator.Apply(100, 1000, 249, out bool capReached);

        Assert.Equal(100, reward);
        Assert.False(capReached);
    }

    [Fact]
    public void Apply_TapersRewardAfterHalfOfLevelCapIsEarned()
    {
        long reward = LevelExperienceRewardCalculator.Apply(100, 1000, 375, out bool capReached);

        Assert.Equal(65, reward);
        Assert.False(capReached);
    }

    [Fact]
    public void Apply_ClampsRewardAtHalfOfLevelExperience()
    {
        long reward = LevelExperienceRewardCalculator.Apply(100, 1000, 490, out bool capReached);

        Assert.Equal(10, reward);
        Assert.True(capReached);
    }

    [Fact]
    public void Apply_ReturnsNothingAfterLevelCapIsReached()
    {
        long reward = LevelExperienceRewardCalculator.Apply(100, 1000, 500, out bool capReached);

        Assert.Equal(0, reward);
        Assert.True(capReached);
    }
}
