using System.Collections.Generic;
using DOL.Database;
using DOL.GS;
using DOL.GS.SalvageCalc;
using Xunit;

namespace DOL.UnitTests.Blackthorn;

public sealed class DarknessFallsMerchantDropTests
{
    [Fact]
    public void SelectDrop_RequiresASealInPotentialLoot()
    {
        Dictionary<string, List<DbItemTemplate>> catalog = new() { ["EmeraldSeal"] = [ChainSword()] };

        Assert.Null(DarknessFallsMerchantDropService.SelectDrop([], catalog, _ => true, _ => 0));
    }

    [Fact]
    public void SelectDrop_UsesOnlyTheMatchingSealMerchant()
    {
        DbItemTemplate emerald = ChainSword("emerald-sword");
        DbItemTemplate sapphire = ChainSword("sapphire-sword");
        Dictionary<string, List<DbItemTemplate>> catalog = new()
        {
            ["EmeraldSeal"] = [emerald],
            ["SapphireSeal"] = [sapphire]
        };

        DbItemTemplate result = DarknessFallsMerchantDropService.SelectDrop(
            ["SapphireSeal"], catalog, _ => true, _ => 0);

        Assert.Same(sapphire, result);
    }

    [Fact]
    public void SelectDrop_FiltersOutItemsThatAreBadForTheClass()
    {
        DbItemTemplate cloth = new() { Id_nb = "cloth", Object_Type = (int)eObjectType.Cloth };
        DbItemTemplate chain = ChainSword();
        Dictionary<string, List<DbItemTemplate>> catalog = new() { ["EmeraldSeal"] = [cloth, chain] };

        DbItemTemplate result = DarknessFallsMerchantDropService.SelectDrop(
            ["EmeraldSeal"], catalog,
            item => item.Object_Type == (int)eObjectType.Sword, _ => 0);

        Assert.Same(chain, result);
    }

    [Fact]
    public void SealActivation_AlwaysCostsTenEmeraldSeals()
    {
        DbInventoryItem item = DormantDrop(20, 37);

        Assert.True(DarknessFallsSealEnhancementService.TryGetSealCost(item, out string seal, out int amount, out _));
        Assert.Equal("EmeraldSeal", seal);
        Assert.Equal(10, amount);
    }

    [Theory]
    [InlineData(20, 37, 20)]
    [InlineData(50, 37, 37)]
    public void CreateDrop_StartsAtPlayerLevelWithoutExceedingMerchantCap(int playerLevel, int merchantLevel, int expected)
    {
        DbItemTemplate merchantItem = ChainSword();
        merchantItem.Level = merchantLevel;

        DarknessFallsMerchantDrop drop = DarknessFallsMerchantDropService.CreateDrop(merchantItem, playerLevel);

        Assert.IsAssignableFrom<DbItemUnique>(drop);
        Assert.Equal(expected, drop.Level);
        Assert.Equal(merchantLevel, drop.MerchantLevel);
        Assert.Equal("Recovered " + merchantItem.Name, drop.Name);
    }

    [Fact]
    public void CreateDrop_UsesRecoveredPrefix()
    {
        DbItemTemplate merchantItem = ChainSword();
        merchantItem.Name = "Exceptional Maligned Avernal Great Sword";

        DarknessFallsMerchantDrop drop = DarknessFallsMerchantDropService.CreateDrop(merchantItem, 20);

        Assert.Equal("Recovered Exceptional Maligned Avernal Great Sword", drop.Name);
    }

    [Fact]
    public void RecoveredItemDelve_ExplainsScalingAndMaximumLevel()
    {
        DbInventoryItem item = DormantDrop(25, 37);
        List<string> delve = new();

        DarknessFallsMerchantDropService.AppendRecoveredDelveInfo(delve, item);

        Assert.Contains("Current power: 68% (item level 25 of 37).", delve);
        Assert.Contains("Maximum item level: 37.", delve);
        Assert.Contains(delve, line => line.Contains("A crafter can enhance this item"));
        Assert.Contains(delve, line => line.Contains("qualifying kills anywhere"));
        Assert.Contains(delve, line => line.Contains("bonuses, and proc strength"));
    }

    [Theory]
    [InlineData("EmeraldSeal", 10, 37, 20)]
    [InlineData("EmeraldSeal", 25, 37, 25)]
    [InlineData("SapphireSeal", 20, 37, 30)]
    [InlineData("SapphireSeal", 35, 37, 35)]
    [InlineData("DiamondSeal", 20, 45, 40)]
    [InlineData("DiamondSeal", 50, 45, 45)]
    public void CreateDrop_AppliesSealTierStartingFloorWithoutExceedingCap(
        string sealId, int playerLevel, int merchantLevel, int expectedLevel)
    {
        DbItemTemplate merchantItem = ChainSword();
        merchantItem.Level = merchantLevel;

        DarknessFallsMerchantDrop drop = DarknessFallsMerchantDropService.CreateDrop(merchantItem, playerLevel, sealId);

        Assert.Equal(expectedLevel, drop.Level);
    }

    [Fact]
    public void CreateDrop_ScalesEveryBonusFromMerchantLevelAndRoundsUp()
    {
        DbItemTemplate merchantItem = ChainSword();
        merchantItem.Bonus1 = 10;
        merchantItem.Bonus2 = 7;
        merchantItem.Bonus3 = 1;
        merchantItem.Bonus10 = 4;
        merchantItem.ExtraBonus = 2;

        DarknessFallsMerchantDrop drop = DarknessFallsMerchantDropService.CreateDrop(merchantItem, 25);

        Assert.Equal(7, drop.Bonus1);
        Assert.Equal(5, drop.Bonus2);
        Assert.Equal(1, drop.Bonus3);
        Assert.Equal(3, drop.Bonus10);
        Assert.Equal(2, drop.ExtraBonus);
    }

    [Theory]
    [InlineData(68, 25, 37, 46)]
    [InlineData(1, 25, 37, 1)]
    [InlineData(68, 37, 37, 68)]
    public void ScaleValue_IsProportionalAndRoundsUp(int original, int currentLevel, int merchantLevel, int expected)
    {
        Assert.Equal(expected, DarknessFallsMerchantDropService.ScaleValue(original, currentLevel, merchantLevel));
    }

    [Fact]
    public void RecoveredItemProc_ScalesDamageAndValueWithoutMutatingSharedSpell()
    {
        DbInventoryItem item = DormantDrop(25, 37);
        Spell original = new(new DbSpell
        {
            Name = "Recovered proc",
            Type = nameof(eSpellType.DirectDamage),
            Target = nameof(eSpellTarget.ENEMY),
            Damage = 68,
            Value = 10
        }, 1);

        Spell scaled = DarknessFallsMerchantDropService.GetLevelScaledProcSpell(item, original);

        Assert.NotSame(original, scaled);
        Assert.Equal(46, scaled.Damage);
        Assert.Equal(7, scaled.Value);
        Assert.Equal(68, original.Damage);
        Assert.Equal(10, original.Value);
    }

    [Fact]
    public void DropMetadata_PreservesStartingLevelAndMerchantCap()
    {
        DbInventoryItem item = DormantDrop(20, 37);

        Assert.True(DarknessFallsMerchantDropService.IsDormantDrop(item));
        Assert.Equal(37, DarknessFallsMerchantDropService.GetLevelCap(item));
        Assert.Equal(20, item.ItemData.GetMetadata().OriginalLevel);
    }

    [Theory]
    [InlineData(20, 5)]
    [InlineData(3, 1)]
    public void RecoveredUnusedItem_SalvagesForOneQuarterNormalValue(int normalValue, int expected)
    {
        DbInventoryItem item = DormantDrop(20, 37);
        item.SalvageWornPercent = 0;

        Assert.Equal(expected, DarknessFallsSalvageCalculator.ApplyRecoveredUnusedPenalty(normalValue, item));
    }

    [Fact]
    public void RecoveredUsedItem_SalvagesForNormalValue()
    {
        DbInventoryItem item = DormantDrop(20, 37);
        item.SalvageWornPercent = 2;

        Assert.Equal(20, DarknessFallsSalvageCalculator.ApplyRecoveredUnusedPenalty(20, item));
    }

    [Fact]
    public void BoughtDarknessFallsItem_IsNotPenalized()
    {
        DbInventoryItem boughtItem = new() { SalvageWornPercent = 0 };

        Assert.Equal(20, DarknessFallsSalvageCalculator.ApplyRecoveredUnusedPenalty(20, boughtItem));
    }

    [Fact]
    public void PotentialLootSeal_MakesMobEligibleWithoutASealInTheKillDrops()
    {
        HashSet<string> seals = new();

        DarknessFallsMerchantDropService.AddPotentialSeals(
            seals, ["some_common_drop", "EmeraldSeal"]);

        Assert.Equal(["EmeraldSeal"], seals);
    }

    private static DbItemTemplate ChainSword(string id = "chain-sword") => new()
    {
        Id_nb = id,
        Object_Type = (int)eObjectType.Sword,
        Item_Type = (int)eInventorySlot.TwoHandWeapon,
        Level = 37
    };

    private static DbInventoryItem DormantDrop(int level, int cap)
    {
        DbInventoryItem item = new() { Level = level, ItemData = new DbItemData { ItemLevelPreEnhancement = level } };
        ItemMetadata metadata = new() { OriginalLevel = level, CurrentLevel = level };
        metadata.AdditionalData.DarknessFallsMerchantDrop = true;
        metadata.AdditionalData.DarknessFallsMerchantLevelCap = cap;
        item.ItemData.SetMetadata(metadata);
        return item;
    }
}
