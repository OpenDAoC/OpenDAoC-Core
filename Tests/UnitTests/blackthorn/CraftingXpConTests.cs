using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class CraftingXpConTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void GetXPMobLevelForRecipeCon_CapsAtOrange()
    {
        int orangeLevel = CraftingMgr.GetXPMobLevelForRecipeCon(50, ConColor.Orange);

        Assert.Equal(orangeLevel, CraftingMgr.GetXPMobLevelForRecipeCon(50, ConColor.Red));
        Assert.Equal(orangeLevel, CraftingMgr.GetXPMobLevelForRecipeCon(50, ConColor.Purple));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetXPMobLevelForRecipeCon_GreenIsWorthLessThanOrange()
    {
        int greenLevel = CraftingMgr.GetXPMobLevelForRecipeCon(50, ConColor.Green);
        int orangeLevel = CraftingMgr.GetXPMobLevelForRecipeCon(50, ConColor.Orange);

        Assert.True(greenLevel < orangeLevel);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CalculateCraftingExperience_UsesCraftTimeAsFractionOfTypicalLevelTime()
    {
        long reward = CraftingMgr.CalculateCraftingExperience(
            playerLevel: 35,
            craftingTimeSeconds: 10,
            levelExperience: 1_000_000);

        Assert.Equal(4_288, reward);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CalculateCraftingExperience_FullTypicalTimeAwardsFullLevel()
    {
        long reward = CraftingMgr.CalculateCraftingExperience(
            playerLevel: 49,
            craftingTimeSeconds: 14_011,
            levelExperience: 1_000_000);

        Assert.Equal(1_000_000, reward);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CalculateCraftingExperience_LevelOneShortCraftAwardsAtLeastOneXp()
    {
        long reward = CraftingMgr.CalculateCraftingExperience(
            playerLevel: 1,
            craftingTimeSeconds: 5,
            levelExperience: 50);

        Assert.Equal(1, reward);
    }

    [Theory]
    [InlineData(0, 10, 1_000_000)]
    [InlineData(50, 10, 1_000_000)]
    [InlineData(35, 0, 1_000_000)]
    [InlineData(35, 10, 0)]
    [Trait("Category", "Unit")]
    public void CalculateCraftingExperience_InvalidInputsAwardNothing(int level, int seconds, long levelExperience)
    {
        Assert.Equal(0, CraftingMgr.CalculateCraftingExperience(level, seconds, levelExperience));
    }
}
