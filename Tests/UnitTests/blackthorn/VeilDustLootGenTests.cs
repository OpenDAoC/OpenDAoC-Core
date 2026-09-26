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
    [InlineData(0, 1)]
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

public sealed class GameVeilDustMerchantTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("zonetome_0", 5)]
    [InlineData("zonetome_172", 5)]
    [InlineData("zonetome_247", 10)]
    [InlineData("zonetome_276", 10)]
    [InlineData("zonetome_245", 10)]
    [InlineData("zonetome_246", 10)]
    [InlineData("zonetome_4", 10)]
    [InlineData("zonetome_116", 10)]
    [InlineData("zonetome_216", 10)]
    [InlineData("zonetome_248", 15)]
    [InlineData("zonetome_249", 15)]
    [InlineData("respec_full", 75)]
    [InlineData("respec_realm", 75)]
    [InlineData("dbe_173953", 3)]
    [InlineData("dbe_598475", 20)]
    [InlineData("dbe_911534", 20)]
    [InlineData("dbe_996055", 20)]
    [InlineData(null, 5)]
    public void GetPrice_StepsUpWithZoneDifficulty(string templateId, int expected)
    {
        Assert.Equal(expected, GameVeilDustMerchant.GetPrice(templateId));
    }
}
