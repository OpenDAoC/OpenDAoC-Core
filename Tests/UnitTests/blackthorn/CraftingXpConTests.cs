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
}
