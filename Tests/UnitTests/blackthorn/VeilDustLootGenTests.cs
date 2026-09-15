using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class VeilDustLootGenTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(1, false, 5)]
    [InlineData(10, false, 5)]
    [InlineData(10, true, 15)]
    [InlineData(11, false, 3)]
    [InlineData(20, true, 10)]
    [InlineData(21, false, 1)]
    [InlineData(30, true, 5)]
    [InlineData(31, false, 0)]
    [InlineData(31, true, 3)]
    [InlineData(40, true, 3)]
    [InlineData(41, true, 1)]
    [InlineData(50, true, 1)]
    [InlineData(51, true, 0)]
    [InlineData(60, false, 0)]
    public void GetDropChancePercent_FollowsLevelBands(int mobLevel, bool isNamed, int expected)
    {
        Assert.Equal(expected, VeilDustLootGen.GetDropChancePercent(mobLevel, isNamed));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(1, 3)]
    [InlineData(9, 3)]
    [InlineData(10, 2)]
    [InlineData(19, 2)]
    [InlineData(20, 1)]
    [InlineData(50, 1)]
    public void GetChestRewardCount_FollowsLevelBands(int mobLevel, int expected)
    {
        Assert.Equal(expected, VeilDustLootGen.GetChestRewardCount(mobLevel));
    }
}
