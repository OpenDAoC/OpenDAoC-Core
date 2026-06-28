using DOL.Database;
using DOL.GS;
using System.Reflection;

namespace Blackthorn.UnitTests;

public sealed class KeepReforgeUtilityBudgetTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void GetUpgradedReforgeProcChance_TreatsZeroAsDefaultTenPercent()
    {
        Assert.Equal(11, KeepReforgeService.GetUpgradedReforgeProcChance(0));
        Assert.Equal(11, KeepReforgeService.GetUpgradedReforgeProcChance(10));
        Assert.Equal(13, KeepReforgeService.GetUpgradedReforgeProcChance(12));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetUpgradedReforgeMaxCharges_OnlyIncreasesChargeCapacity()
    {
        Assert.Equal(0, KeepReforgeService.GetUpgradedReforgeMaxCharges(0));
        Assert.Equal(15, KeepReforgeService.GetUpgradedReforgeMaxCharges(10));
        Assert.Equal(25, KeepReforgeService.GetUpgradedReforgeMaxCharges(20));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HasReforgeProcUpgradeApplied_DetectsPreviousKeepReforgeMarkers()
    {
        var creatorMarked = new DbInventoryItem { Creator = "Reforged at Caer Benowyc by Smith" };
        var descriptionMarked = new DbInventoryItem { Description = "Reforged in Caer Benowyc.\nOriginal description." };
        var breadcrumbMarked = new DbInventoryItem();
        breadcrumbMarked.AddBreadcrumb("Keep Reforged");

        Assert.True(InvokeHasReforgeProcUpgradeApplied(creatorMarked));
        Assert.True(InvokeHasReforgeProcUpgradeApplied(descriptionMarked));
        Assert.True(InvokeHasReforgeProcUpgradeApplied(breadcrumbMarked));
        Assert.False(InvokeHasReforgeProcUpgradeApplied(new DbInventoryItem { Creator = "Original Crafter" }));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyReforgeProcUpgrade_DoesNotStackWhenAlreadyApplied()
    {
        var chargedItem = new DbInventoryItem
        {
            Charges = 1,
            MaxCharges = 15,
            Charges1 = 1,
            MaxCharges1 = 10,
        };
        var procItem = new DbInventoryItem
        {
            ProcSpellID = 123,
            ProcChance = 11,
        };

        InvokeApplyReforgeProcUpgrade(chargedItem, alreadyApplied: true);
        InvokeApplyReforgeProcUpgrade(procItem, alreadyApplied: true);

        Assert.Equal(15, chargedItem.MaxCharges);
        Assert.Equal(10, chargedItem.MaxCharges1);
        Assert.Equal(11, procItem.ProcChance);
    }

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
    public void ValidateStats_RejectsMoreStatLinesThanOriginalItemHad()
    {
        var item = new DbInventoryItem
        {
            Name = "Two Slot Ring",
            Level = 50,
            Item_Type = 23,
            Object_Type = (int)eObjectType.Magical,
            Bonus1Type = (int)eProperty.Strength,
            Bonus1 = 3,
            Bonus2Type = (int)eProperty.Constitution,
            Bonus2 = 3,
            Utility = 100,
        };

        KeepReforgeValidationResult result = KeepReforgeService.ValidateStats(
            item,
            new[]
            {
                new KeepReforgeStatLine { property = (int)eProperty.Strength, value = 3 },
                new KeepReforgeStatLine { property = (int)eProperty.Constitution, value = 3 },
                new KeepReforgeStatLine { property = (int)eProperty.Dexterity, value = 3 },
            });

        Assert.False(result.success);
        Assert.Contains("original slots", result.error);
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
    public void UtilityCalculation_IsSharedByItemTemplateAndGameInventoryItem()
    {
        var template = new DbItemTemplate
        {
            Name = "Vexclaw Style Mitts",
            Level = 50,
            Bonus1Type = (int)eProperty.Resist_Cold,
            Bonus1 = 10,
            Bonus2Type = (int)eProperty.Resist_Spirit,
            Bonus2 = 10,
            Bonus3Type = (int)eProperty.MaxMana,
            Bonus3 = 8,
            Bonus4Type = (int)eProperty.Constitution,
            Bonus4 = 12,
        };

        var inventoryItem = new GameInventoryItem(new DbInventoryItem(template));

        Assert.Equal(64.00, Math.Round(template.GetTotalUtility(), 2));
        Assert.Equal(template.GetTotalUtility(), inventoryItem.GetTotalUtility());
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

    [Fact]
    [Trait("Category", "Unit")]
    public void AssignStats_ClearsInheritedExtraBonusSlot()
    {
        var item = new DbInventoryItem
        {
            Name = "Hidden Cap Greatsword",
            Level = 50,
            Item_Type = (int)eInventorySlot.TwoHandWeapon,
            Object_Type = (int)eObjectType.TwoHandedWeapon,
            ExtraBonusType = (int)eProperty.QuiCapBonus,
            ExtraBonus = 25,
        };

        InvokeAssignStats(
            item,
            new List<KeepReforgeStatLine>
            {
                new() { property = (int)eProperty.Quickness, value = 25 },
            });

        Assert.Equal(0, item.ExtraBonusType);
        Assert.Equal(0, item.ExtraBonus);
    }

    private static void InvokeAssignStats(DbInventoryItem item, List<KeepReforgeStatLine> stats)
    {
        typeof(KeepReforgeService)
            .GetMethod("AssignStats", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { item, stats });
    }

    private static bool InvokeHasReforgeProcUpgradeApplied(DbInventoryItem item)
    {
        return (bool)typeof(KeepReforgeService)
            .GetMethod("HasReforgeProcUpgradeApplied", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { item })!;
    }

    private static void InvokeApplyReforgeProcUpgrade(DbInventoryItem item, bool alreadyApplied)
    {
        typeof(KeepReforgeService)
            .GetMethod("ApplyReforgeProcUpgrade", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { item, alreadyApplied });
    }
}
