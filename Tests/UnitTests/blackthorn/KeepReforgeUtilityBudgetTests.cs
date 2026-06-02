using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class KeepReforgeUtilityBudgetTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void ValidateStats_AllowsExistingStatsWhenCachedUtilityIsRoundedDown()
    {
        var item = new DbInventoryItem
        {
            Name = "Rounded Utility Hauberk",
            Level = 50,
            Item_Type = (int)eInventorySlot.TorsoArmor,
            Object_Type = (int)eObjectType.Scale,
            Bonus1Type = (int)eProperty.Strength,
            Bonus1 = 53,
            Bonus2Type = (int)eProperty.Resist_Body,
            Bonus2 = 10,
            Utility = 55.30,
        };

        List<KeepReforgeStatLine> currentStats = KeepReforgeService.GetCurrentStatLines(item);

        KeepReforgeValidationResult result = KeepReforgeService.ValidateStats(item, currentStats);

        Assert.True(result.success, result.error);
        Assert.Equal(55.34, result.finalUtility);
    }
}
