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

    [Fact]
    [Trait("Category", "Unit")]
    public void GetCurrentStatLines_DefaultsAllSkillsToLocked()
    {
        var item = new DbInventoryItem
        {
            Name = "Skillful Ring",
            Level = 50,
            Item_Type = 23,
            Object_Type = (int)eObjectType.Magical,
            Bonus1Type = (int)eProperty.AllSkills,
            Bonus1 = 3,
            Utility = 15,
        };

        List<KeepReforgeStatLine> currentStats = KeepReforgeService.GetCurrentStatLines(item);

        Assert.Single(currentStats);
        Assert.True(currentStats[0].locked);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ValidateStats_RejectsLockedStatChangedFromOriginalValue()
    {
        var item = new DbInventoryItem
        {
            Name = "Bound Ring",
            Level = 50,
            Item_Type = 23,
            Object_Type = (int)eObjectType.Magical,
            Bonus1Type = (int)eProperty.AllSkills,
            Bonus1 = 3,
            Utility = 15,
        };

        KeepReforgeValidationResult result = KeepReforgeService.ValidateStats(
            item,
            new[]
            {
                new KeepReforgeStatLine
                {
                    property = (int)eProperty.AllSkills,
                    value = 4,
                    locked = true,
                },
            });

        Assert.False(result.success);
        Assert.Contains("original value", result.error);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ValidateStats_ChargesUtilityForAcuity()
    {
        var item = new DbInventoryItem
        {
            Name = "Seer Ring",
            Level = 50,
            Item_Type = 23,
            Object_Type = (int)eObjectType.Magical,
            Bonus1Type = (int)eProperty.Acuity,
            Bonus1 = 75,
            Utility = 50,
        };

        KeepReforgeValidationResult result = KeepReforgeService.ValidateStats(
            item,
            new[] { new KeepReforgeStatLine { property = (int)eProperty.Acuity, value = 75 } });

        Assert.True(result.success, result.error);
        Assert.Equal(50.00, result.finalUtility);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ValidateStats_ChargesUtilityForAllArcherySkills()
    {
        var item = new DbInventoryItem
        {
            Name = "Bowmaster Gem",
            Level = 50,
            Item_Type = 23,
            Object_Type = (int)eObjectType.Magical,
            Bonus1Type = (int)eProperty.AllArcherySkills,
            Bonus1 = 10,
            Utility = 50,
        };

        KeepReforgeValidationResult result = KeepReforgeService.ValidateStats(
            item,
            new[] { new KeepReforgeStatLine { property = (int)eProperty.AllArcherySkills, value = 10 } });

        Assert.True(result.success, result.error);
        Assert.Equal(50.00, result.finalUtility);
    }
}
