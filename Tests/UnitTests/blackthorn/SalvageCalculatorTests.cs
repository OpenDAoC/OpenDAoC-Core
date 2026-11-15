using DOL.Database;
using DOL.GS;
using DOL.GS.SalvageCalc;
using DOL.GS.ServerProperties;

namespace Blackthorn.UnitTests;

public sealed class SalvageCalculatorTests
{
    public SalvageCalculatorTests()
    {
        SalvageCalculator.Init();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FindHighestAffordableTier_PrefersOriginalTierWhenOneItemFits()
    {
        int affordableTier = SalvageCalculator.FindHighestAffordableTier(
            startingTier: 9,
            cap: SalvageCalculator.MetalBarCost[9],
            tierUnitPrices: SalvageCalculator.MetalBarCost);

        Assert.Equal(9, affordableTier);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FindHighestAffordableTier_DowngradesOnlyWhenCurrentTierCannotFitSingleItem()
    {
        int affordableTier = SalvageCalculator.FindHighestAffordableTier(
            startingTier: 2,
            cap: 500,
            tierUnitPrices: SalvageCalculator.MetalBarCost);

        Assert.Equal(1, affordableTier);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ClampYieldCountToValueCap_ReducesCountAtChosenTier()
    {
        int clamped = SalvageCalculator.ClampYieldCountToValueCap(5, SalvageCalculator.MetalBarCost[9], SalvageCalculator.MetalBarCost[9] * 3L);

        Assert.Equal(3, clamped);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SkillPenaltyStyleFlooring_ShouldPreserveOneWhenFractionalResultIsPositive()
    {
        float penalizedAmount = 1 * (1 - 1.86f * 0.3f);
        int floored = (int)Math.Floor(penalizedAmount);
        int preserved = penalizedAmount > 0 ? Math.Max(floored, 1) : Math.Max(floored, 0);

        Assert.Equal(1, preserved);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(12, 58, 504, 8)]
    [InlineData(12, 58, 696, 12)]
    [InlineData(12, 58, 0, 12)]
    public void ClampYieldCountToValueCap_UsesSingleCap(int desiredCount, long materialUnitPrice, long cap, long expected)
    {
        int clamped = SalvageCalculator.ClampYieldCountToValueCap(desiredCount, materialUnitPrice, cap);

        Assert.Equal(expected, clamped);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ClampYieldCountToValueCap_UsesMostRestrictiveCapAcrossInputs()
    {
        int clamped = SalvageCalculator.ClampYieldCountToValueCap(12, 58, 1000, 504, 800);

        Assert.Equal(8, clamped);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 58, 504, 0)]
    [InlineData(12, 0, 504, 12)]
    [InlineData(12, 58, -1, 12)]
    public void ClampYieldCountToValueCap_LeavesNonActionableInputsAlone(int desiredCount, long materialUnitPrice, long cap, int expected)
    {
        int clamped = SalvageCalculator.ClampYieldCountToValueCap(desiredCount, materialUnitPrice, cap);

        Assert.Equal(expected, clamped);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(10, 0, 5)]
    [InlineData(10, 50, 10)]
    [InlineData(10, 100, 15)]
    [InlineData(10, -20, 5)]
    [InlineData(10, 120, 15)]
    public void ApplyWornSalvageBonus_ScalesFromHalfBaseToOneAndAHalfBase(int previousBase, int wornPercent, int expected)
    {
        int adjusted = SalvageCalculator.ApplyWornSalvageBonus(previousBase, wornPercent);

        Assert.Equal(expected, adjusted);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FreshLinenClothGloves_SalvageDoesNotReturnMoreClothThanRecipeConsumes()
    {
        const int glovesCrafted = 25;
        const int linenSquaresPerRecipe = 4;
        const int baseLinenSquaresSalvagedPerGlove = 8;
        const int freshItemSalvageWearPercent = 0;

        int linenSquaresConsumed = glovesCrafted * linenSquaresPerRecipe;
        int linenSquaresReturned = glovesCrafted * SalvageCalculator.ApplyWornSalvageBonus(
            baseLinenSquaresSalvagedPerGlove,
            freshItemSalvageWearPercent);

        Assert.Equal(100, linenSquaresConsumed);
        Assert.Equal(100, linenSquaresReturned);
        Assert.True(linenSquaresReturned <= linenSquaresConsumed);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyGlobalSalvageYieldMultiplier_DoesNotReduceCraftedItems()
    {
        double originalMultiplier = Properties.SALVAGE_YIELD_MULTIPLIER;
        Properties.SALVAGE_YIELD_MULTIPLIER = 0.5;

        try
        {
            Assert.Equal(10, SalvageCalculator.ApplyGlobalSalvageYieldMultiplier(10, isCrafted: true));
            Assert.Equal(5, SalvageCalculator.ApplyGlobalSalvageYieldMultiplier(10, isCrafted: false));
        }
        finally
        {
            Properties.SALVAGE_YIELD_MULTIPLIER = originalMultiplier;
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetSalvageWornPercent_UsesSeparateSalvageWearValue()
    {
        DbInventoryItem item = CreateConditionedItem(condition: 25000, maxCondition: 50000);
        item.SalvageWornPercent = 50;

        Assert.Equal(50, GameInventoryItem.GetSalvageWornPercent(item));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 0)]
    [InlineData(50, 50)]
    [InlineData(100, 100)]
    public void GetSalvageUseBonusPercent_MapsSalvageWearToDisplayBonus(int salvageWornPercent, int expectedBonusPercent)
    {
        DbInventoryItem item = CreateConditionedItem(condition: 50000, maxCondition: 50000);
        item.SalvageWornPercent = (byte)salvageWornPercent;

        Assert.Equal(expectedBonusPercent, GameInventoryItem.GetSalvageUseBonusPercent(item));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void WriteSalvageYieldInfo_AddsSalvageUseBonusToDelve()
    {
        DbInventoryItem item = CreateConditionedItem(condition: 50000, maxCondition: 50000);
        item.SalvageWornPercent = 50;
        List<string> delve = new();

        GameInventoryItem.WriteSalvageYieldInfo(delve, item);

        Assert.Contains("- Salvage Use Bonus: +50%", delve);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void WriteSalvageYieldInfo_HidesFreshItemBaseline()
    {
        DbInventoryItem item = CreateConditionedItem(condition: 50000, maxCondition: 50000);
        item.SalvageWornPercent = 0;
        List<string> delve = new();

        GameInventoryItem.WriteSalvageYieldInfo(delve, item);

        Assert.Empty(delve);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(100)]
    public void DarknessFallsItem_HidesSalvageUseBonusButPreservesCombatWear(byte wearPercent)
    {
        DbInventoryItem item = CreateConditionedItem(condition: 50000, maxCondition: 50000);
        item.PackageID = "darknessfallsmerchants";
        item.SalvageWornPercent = wearPercent;
        List<string> delve = new();

        GameInventoryItem.WriteSalvageYieldInfo(delve, item);

        Assert.Equal(0, GameInventoryItem.GetSalvageUseBonusPercent(item));
        Assert.Equal(wearPercent, GameInventoryItem.GetSalvageWornPercent(item));
        Assert.Empty(delve);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyMobKillSalvageWear_AddsTwoPercentPerKillAndCapsAtHundred()
    {
        DbInventoryItem item = CreateConditionedItem(condition: 50000, maxCondition: 50000);

        Assert.True(GameInventoryItem.ApplyMobKillSalvageWear(item));
        Assert.Equal(2, item.SalvageWornPercent);
        Assert.Equal(50000, item.Condition);

        item.SalvageWornPercent = 99;

        Assert.True(GameInventoryItem.ApplyMobKillSalvageWear(item));
        Assert.Equal(100, item.SalvageWornPercent);
        Assert.Equal(50000, item.Condition);
        Assert.False(GameInventoryItem.ApplyMobKillSalvageWear(item));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("dbe_730763", "woolen_cloth_squares")]
    [InlineData("dbe_70333", "tempered_leather_squares")]
    [InlineData("dbe_972077", "duskwood_wooden_boards")]
    [InlineData("dbe_562730", "arcanium_metal_bars")]
    public void TryGetDefaultMaterialIdForLoot_UsesTrashlootFamilyAndTier(string trashlootId, string expectedMaterialId)
    {
        bool found = TrashLootSalvageCalculator.TryGetDefaultMaterialIdForLoot(trashlootId, out string materialId);

        Assert.True(found);
        Assert.Equal(expectedMaterialId, materialId);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(2, 3)]
    [InlineData(3, 5)]
    [InlineData(8, 12)]
    public void CalculateTrashlootPriceFromMaterial_ReturnsOneAndAHalfMaterialPrice(long materialPrice, long expectedPrice)
    {
        DbItemTemplate material = new()
        {
            Id_nb = "test_material",
            Name = "test material",
            Price = materialPrice
        };

        long price = TrashlootLootGen.CalculateTrashlootPriceFromMaterial(material);

        Assert.Equal(expectedPrice, price);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 0)]
    [InlineData(10, 3)]
    [InlineData(20, 7)]
    [InlineData(25, 8)]
    [InlineData(35, 12)]
    [InlineData(50, 17)]
    [InlineData(75, 25)]
    [InlineData(100, 33)]
    public void ScaleTrashlootDropChance_ReturnsAboutOneThird(int originalChance, int expectedChance)
    {
        int scaledChance = TrashlootLootGen.ScaleTrashlootDropChance(originalChance);

        Assert.Equal(expectedChance, scaledChance);
    }

    private static DbInventoryItem CreateConditionedItem(int condition, int maxCondition)
    {
        DbItemTemplate template = new()
        {
            Id_nb = "test_salvage_item",
            Name = "test salvage item",
            Level = 1,
            Object_Type = (int)eObjectType.Cloth,
            PackSize = 1,
            MaxCondition = maxCondition,
            MaxDurability = maxCondition,
            Condition = maxCondition,
            Durability = maxCondition
        };

        DbInventoryItem item = new(template)
        {
            Condition = condition
        };

        return item;
    }
}
