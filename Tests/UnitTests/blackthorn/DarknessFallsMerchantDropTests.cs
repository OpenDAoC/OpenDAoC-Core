using System.Linq;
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

    [Theory]
    [InlineData(eRealm.Albion)]
    [InlineData(eRealm.Midgard)]
    [InlineData(eRealm.Hibernia)]
    public void RealmFilter_AcceptsOnlyThePlayersRealmAndNeutralItems(eRealm playerRealm)
    {
        DbItemTemplate matching = ChainSword("matching");
        matching.Realm = (int)playerRealm;
        DbItemTemplate neutral = ChainSword("neutral");
        neutral.Realm = (int)eRealm.None;
        eRealm foreignRealm = playerRealm == eRealm.Albion ? eRealm.Midgard : eRealm.Albion;
        DbItemTemplate foreign = ChainSword("foreign");
        foreign.Realm = (int)foreignRealm;

        Assert.True(DarknessFallsMerchantDropService.IsAvailableToRealm(matching, playerRealm));
        Assert.True(DarknessFallsMerchantDropService.IsAvailableToRealm(neutral, playerRealm));
        Assert.False(DarknessFallsMerchantDropService.IsAvailableToRealm(foreign, playerRealm));
    }

    [Theory]
    [InlineData(eRealm.Midgard, ArmorLevel.Chain, eObjectType.Chain)]
    [InlineData(eRealm.Albion, ArmorLevel.Chain, eObjectType.Chain)]
    [InlineData(eRealm.Hibernia, ArmorLevel.Scale, eObjectType.Scale)]
    [InlineData(eRealm.Hibernia, ArmorLevel.Reinforced, eObjectType.Reinforced)]
    public void ArmorAbility_MapsToThePlayersHighestArmorType(
        eRealm realm, int armorLevel, eObjectType expectedArmorType)
    {
        Assert.Equal(expectedArmorType,
            DarknessFallsMerchantDropService.GetArmorTypeForAbility(realm, armorLevel));
    }

    [Fact]
    public void ChainWearer_CannotReceiveClothAsRecoveredArmor()
    {
        DbItemTemplate cloth = new() { Id_nb = "cloth", Object_Type = (int)eObjectType.Cloth };
        DbItemTemplate chain = new() { Id_nb = "chain", Object_Type = (int)eObjectType.Chain };

        Assert.False(DarknessFallsMerchantDropService.IsBestArmorTier(
            eRealm.Midgard, ArmorLevel.Chain, cloth));
        Assert.True(DarknessFallsMerchantDropService.IsBestArmorTier(
            eRealm.Midgard, ArmorLevel.Chain, chain));
    }

    [Fact]
    public void SelectDrop_ExcludesJewelryAndSelectsOnlyArmorOrWeapons()
    {
        DbItemTemplate weapon = ChainSword();
        DbItemTemplate armor = new() { Id_nb = "chain-armor", Object_Type = (int)eObjectType.Chain };
        DbItemTemplate jewelry = new() { Id_nb = "jewelry", Object_Type = (int)eObjectType.Magical };
        Dictionary<string, List<DbItemTemplate>> catalog = new()
        {
            ["EmeraldSeal"] = [jewelry, weapon, armor]
        };
        List<int> requestedMaximums = new();

        DbItemTemplate first = DarknessFallsMerchantDropService.SelectDrop(
            ["EmeraldSeal"], catalog, _ => true, max => { requestedMaximums.Add(max); return 0; });
        DbItemTemplate second = DarknessFallsMerchantDropService.SelectDrop(
            ["EmeraldSeal"], catalog, _ => true, max => { requestedMaximums.Add(max); return 1; });
        Assert.Same(weapon, first);
        Assert.Same(armor, second);
        Assert.Equal([1, 1], requestedMaximums);
    }

    [Theory]
    [InlineData("EmeraldSeal", 10)]
    [InlineData("SapphireSeal", 5)]
    [InlineData("DiamondSeal", 5)]
    public void DropChance_DependsOnSelectedSealTier(string sealId, int expectedChance)
    {
        Assert.Equal(expectedChance, DarknessFallsMerchantDropService.GetDropChancePercent(sealId));
    }

    [Theory]
    [InlineData("EmeraldSeal")]
    [InlineData("SapphireSeal")]
    [InlineData("DiamondSeal")]
    public void SealActivation_CostsFiveMatchingTierSeals(string expectedSeal)
    {
        DbInventoryItem item = DormantDrop(20, 37, expectedSeal);

        Assert.True(DarknessFallsSealEnhancementService.TryGetSealCost(item, out string seal, out int amount, out _));
        Assert.Equal(expectedSeal, seal);
        Assert.Equal(5, amount);
    }

    [Fact]
    public void SealActivation_RejectsRecoveredItemWithoutPersistedTier()
    {
        DbInventoryItem item = DormantDrop(20, 37, string.Empty);

        Assert.False(DarknessFallsSealEnhancementService.TryGetSealCost(item, out _, out _, out string error));
        Assert.Contains("no seal tier", error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EnhancementRoute_IsAlwaysDerivedFromItem(bool recovered)
    {
        DbInventoryItem item = recovered ? DormantDrop(20, 37) : new DbInventoryItem();

        Assert.Equal(recovered, EnhanceGetPlayers.UsesDarknessFallsSeals(item));
    }

    [Fact]
    public void SealRewards_RejectOrdinaryEnhancedItem()
    {
        DbInventoryItem item = new()
        {
            ItemData = new DbItemData
            {
                BaseEnhancementType = (int)eCraftingSkill.Fletching,
                QualityAssessmentCompleted = false
            }
        };

        Assert.False(DarknessFallsSealEnhancementService.CanApplySealRewards(item));
    }

    [Fact]
    public void SealRewards_AcceptRecoveredEnhancedItemDuringQualityAssessment()
    {
        DbInventoryItem item = DormantDrop(20, 37);
        item.ItemData.BaseEnhancementType = (int)eCraftingSkill.Fletching;
        item.ItemData.QualityAssessmentCompleted = false;

        Assert.True(DarknessFallsSealEnhancementService.CanApplySealRewards(item));
    }

    [Theory]
    [InlineData(20, 37, 20)]
    [InlineData(50, 37, 36)]
    public void CreateDrop_StartsAtPlayerLevelWithoutExceedingTierCap(int playerLevel, int merchantLevel, int expected)
    {
        DbItemTemplate merchantItem = ChainSword();
        merchantItem.Level = merchantLevel;

        DarknessFallsMerchantDrop drop = DarknessFallsMerchantDropService.CreateDrop(merchantItem, playerLevel, "EmeraldSeal", eRealm.Midgard);

        Assert.IsAssignableFrom<DbItemUnique>(drop);
        Assert.Equal(expected, drop.Level);
        Assert.Equal(36, drop.MerchantLevel);
        Assert.Equal("Recovered " + merchantItem.Name, drop.Name);
    }

    [Fact]
    public void CreateDrop_UsesRecoveredPrefix()
    {
        DbItemTemplate merchantItem = ChainSword();
        merchantItem.Name = "Exceptional Maligned Avernal Great Sword";

        DarknessFallsMerchantDrop drop = DarknessFallsMerchantDropService.CreateDrop(merchantItem, 20, "EmeraldSeal", eRealm.Midgard);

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
        Assert.Contains(delve, line => line.Contains("5 emerald seals"));
        Assert.Contains(delve, line => line.Contains("qualifying kills anywhere"));
        Assert.Contains(delve, line => line.Contains("bonuses, and proc strength"));
        Assert.Contains("Unused recovered item salvage yield: 25% of normal.", delve);
    }

    [Theory]
    [InlineData("EmeraldSeal", 10, 50, 20, 36)]
    [InlineData("EmeraldSeal", 50, 25, 36, 36)]
    [InlineData("SapphireSeal", 20, 50, 30, 44)]
    [InlineData("SapphireSeal", 50, 35, 44, 44)]
    [InlineData("DiamondSeal", 20, 50, 40, 49)]
    [InlineData("DiamondSeal", 50, 45, 49, 49)]
    public void CreateDrop_AppliesSealTierStartingFloorWithoutExceedingCap(
        string sealId, int playerLevel, int merchantLevel, int expectedLevel, int expectedCap)
    {
        DbItemTemplate merchantItem = ChainSword();
        merchantItem.Level = merchantLevel;

        DarknessFallsMerchantDrop drop = DarknessFallsMerchantDropService.CreateDrop(merchantItem, playerLevel, sealId, eRealm.Midgard);

        Assert.Equal(expectedLevel, drop.Level);
        Assert.Equal(expectedCap, drop.MerchantLevel);
        Assert.Equal(sealId, drop.SealId);
        Assert.Equal(merchantItem.Id_nb, drop.SourceItemId);
    }

    [Theory]
    [InlineData("EmeraldSeal", 36)]
    [InlineData("SapphireSeal", 44)]
    [InlineData("DiamondSeal", 49)]
    public void SealTierDefinesRecoveredItemMaximumLevel(string sealId, int expectedMaximum)
    {
        Assert.Equal(expectedMaximum, DarknessFallsMerchantDropService.GetMaximumLevel(sealId));
    }

    [Fact]
    public void LowestEligibleSealTierWinsForOverlappingMerchantItem()
    {
        DbItemTemplate shared = ChainSword("shared");
        Dictionary<string, List<DbItemTemplate>> catalog = new()
        {
            ["EmeraldSeal"] = [shared],
            ["SapphireSeal"] = [shared],
            ["DiamondSeal"] = [shared]
        };

        string selected = DarknessFallsMerchantDropService.ResolveLowestEligibleSealId(
            shared, ["DiamondSeal", "SapphireSeal", "EmeraldSeal"], catalog);

        Assert.Equal("EmeraldSeal", selected);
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

        DarknessFallsMerchantDrop drop = DarknessFallsMerchantDropService.CreateDrop(merchantItem, 25, "EmeraldSeal", eRealm.Midgard);

        Assert.Equal(7, drop.Bonus1);
        Assert.Equal(5, drop.Bonus2);
        Assert.Equal(1, drop.Bonus3);
        Assert.Equal(3, drop.Bonus10);
        Assert.Equal(2, drop.ExtraBonus);
    }

    [Theory]
    [InlineData(eRealm.Albion)]
    [InlineData(eRealm.Midgard)]
    [InlineData(eRealm.Hibernia)]
    public void CreateDrop_AssignsTheReceivingPlayersRealm(eRealm playerRealm)
    {
        DbItemTemplate foreignMerchantItem = ChainSword();
        foreignMerchantItem.Realm = playerRealm == eRealm.Albion
            ? (int)eRealm.Midgard
            : (int)eRealm.Albion;

        DarknessFallsMerchantDrop drop = DarknessFallsMerchantDropService.CreateDrop(
            foreignMerchantItem, 25, "EmeraldSeal", playerRealm);

        Assert.Equal((int)playerRealm, drop.Realm);
    }

    [Theory]
    [InlineData(68, 25, 37, 46)]
    [InlineData(1, 25, 37, 1)]
    [InlineData(68, 37, 37, 68)]
    public void ScaleValue_IsProportionalAndRoundsUp(int original, int currentLevel, int merchantLevel, int expected)
    {
        Assert.Equal(expected, DarknessFallsMerchantDropService.ScaleValue(original, currentLevel, merchantLevel));
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 26)]
    [InlineData(2, 32)]
    [InlineData(3, 37)]
    [InlineData(4, 37)]
    public void ProgressionTarget_DistributesEveryLevelAcrossEnhancementRewards(int completedRewards, int expectedLevel)
    {
        Assert.Equal(expectedLevel,
            DarknessFallsMerchantDropService.CalculateProgressionTargetLevel(20, 37, completedRewards, 3));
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
        Assert.Equal("EmeraldSeal", DarknessFallsMerchantDropService.GetSealId(item));
        Assert.Equal("chain-sword", DarknessFallsMerchantDropService.GetSourceItemId(item));
    }

    [Fact]
    public void DropMetadata_ClonesTierAndMerchantSourceIdentity()
    {
        DbInventoryItem item = DormantDrop(30, 45, "DiamondSeal", "diamond-sword");
        ItemMetadata copied = item.ItemData.GetMetadata();
        DbItemData cloneTarget = new();

        cloneTarget.SetMetadata(copied);

        Assert.Equal("DiamondSeal", cloneTarget.GetMetadata().AdditionalData.DarknessFallsMerchantSealId);
        Assert.Equal("diamond-sword", cloneTarget.GetMetadata().AdditionalData.DarknessFallsMerchantSourceItemId);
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
    public void RecoveredUnusedItem_GetsQuarterOfNormalUnwornSalvage()
    {
        DbInventoryItem item = DormantDrop(20, 37);
        item.SalvageWornPercent = 0;
        int normalUnwornValue = SalvageCalculator.ApplyWornSalvageBonus(20, 0);

        int recoveredValue = DarknessFallsSalvageCalculator.ApplyRecoveredUnusedPenalty(normalUnwornValue, item);

        Assert.Equal(2, recoveredValue);
    }

    [Fact]
    public void RecoveredFullyWornItem_GetsNormalFullWearBonus()
    {
        DbInventoryItem item = DormantDrop(20, 37);
        item.SalvageWornPercent = GameInventoryItem.SalvageWearCapPercent;
        int normalFullyWornValue = SalvageCalculator.ApplyWornSalvageBonus(20, item.SalvageWornPercent);

        int recoveredValue = DarknessFallsSalvageCalculator.ApplyRecoveredUnusedPenalty(normalFullyWornValue, item);

        Assert.Equal(30, recoveredValue);
    }

    [Fact]
    public void PotentialLootSeal_MakesMobEligibleWithoutASealInTheKillDrops()
    {
        HashSet<string> seals = new();

        DarknessFallsMerchantDropService.AddPotentialSeals(
            seals, ["some_common_drop", "EmeraldSeal"]);

        Assert.Equal(["EmeraldSeal"], seals);
    }

    [Theory]
    // The fiery seals and the Master Daemon Seal are alternate drops of a tier, not tiers of their
    // own. The recovered item drop service used to know only the three canonical ids, so a mob that
    // dropped one of these was read as dropping no seal at all and never produced a recovered item.
    [InlineData("FieryEmeraldSeal", "EmeraldSeal")]
    [InlineData("FierySapphireSeal", "SapphireSeal")]
    [InlineData("FieryDiamondSeal", "DiamondSeal")]
    [InlineData("MasterDaemonSeal", "DiamondSeal")]
    // A canonical id is already what it spends as.
    [InlineData("EmeraldSeal", "EmeraldSeal")]
    [InlineData("SapphireSeal", "SapphireSeal")]
    [InlineData("DiamondSeal", "DiamondSeal")]
    public void EverySealVariantSpendsAsItsTier(string sealId, string expectedTier)
    {
        Assert.True(DarknessFallsSeals.IsSeal(sealId));
        Assert.Equal(expectedTier, DarknessFallsSeals.GetCanonicalId(sealId));

        // The tier's numbers follow the variant, rather than falling back to the "not a seal" answers.
        Assert.Equal(DarknessFallsSeals.GetRank(expectedTier), DarknessFallsSeals.GetRank(sealId));
        Assert.Equal(DarknessFallsSeals.GetMaximumLevel(expectedTier), DarknessFallsSeals.GetMaximumLevel(sealId));
        Assert.Equal(DarknessFallsSeals.GetStartingLevelFloor(expectedTier), DarknessFallsSeals.GetStartingLevelFloor(sealId));
        Assert.Equal(DarknessFallsSeals.GetDropChancePercent(expectedTier), DarknessFallsSeals.GetDropChancePercent(sealId));
    }

    [Fact]
    public void PotentialSealsAreRecordedAsTheTierTheySpendAs()
    {
        HashSet<string> seals = new();

        DarknessFallsMerchantDropService.AddPotentialSeals(
            seals, ["FieryDiamondSeal", "MasterDaemonSeal", "chain-sword", "FieryEmeraldSeal"]);

        // Both diamond variants collapse onto the one tier, and the sword is not a seal at all.
        Assert.Equal(["DiamondSeal", "EmeraldSeal"], seals.OrderBy(id => id));
    }

    [Fact]
    public void ANonSealIsAnsweredWithTheHarmlessDefaults()
    {
        Assert.False(DarknessFallsSeals.IsSeal("chain-sword"));
        Assert.Null(DarknessFallsSeals.GetCanonicalId("chain-sword"));
        Assert.Equal(int.MaxValue, DarknessFallsSeals.GetRank("chain-sword"));
        Assert.Equal(0, DarknessFallsSeals.GetMaximumLevel("chain-sword"));
        Assert.Equal(0, DarknessFallsSeals.GetStartingLevelFloor("chain-sword"));
        Assert.Equal("seals", DarknessFallsSeals.GetDisplayName("chain-sword"));
        // Priced in something that is not a seal, only that thing pays for it.
        Assert.Equal(["chain-sword"], DarknessFallsSeals.GetAcceptedIds("chain-sword"));
    }

    [Theory]
    // The currency merchants and the enhancement cost read the same list, so a seal a merchant
    // takes is always one the enhancement will spend, and the reverse.
    [InlineData("DOL.GS.GameEmeraldSealsMerchant", "EmeraldSeal")]
    [InlineData("DOL.GS.GameSapphireSealsMerchant", "SapphireSeal")]
    [InlineData("DOL.GS.GameDiamondSealsMerchant", "DiamondSeal")]
    public void AMerchantTakesExactlyTheSealsItsTierAccepts(string merchantClassType, string expectedTier)
    {
        Assert.True(DarknessFallsSeals.TryGetTierForMerchantClass(merchantClassType, out DarknessFallsSealTier tier));
        Assert.Equal(expectedTier, tier.Id);
        Assert.Equal(tier.AcceptedIds, DarknessFallsSealEnhancementService.GetAcceptedSealIds(expectedTier));

        foreach (string acceptedId in tier.AcceptedIds)
            Assert.True(DarknessFallsSealEnhancementService.IsAcceptedSeal(expectedTier, acceptedId));
    }

    private static DbItemTemplate ChainSword(string id = "chain-sword") => new()
    {
        Id_nb = id,
        Object_Type = (int)eObjectType.Sword,
        Item_Type = (int)eInventorySlot.TwoHandWeapon,
        Level = 37
    };

    private static DbInventoryItem DormantDrop(int level, int cap, string sealId = "EmeraldSeal", string sourceItemId = "chain-sword")
    {
        DbInventoryItem item = new() { Level = level, ItemData = new DbItemData { ItemLevelPreEnhancement = level } };
        ItemMetadata metadata = new() { OriginalLevel = level, CurrentLevel = level };
        metadata.AdditionalData.DarknessFallsMerchantDrop = true;
        metadata.AdditionalData.DarknessFallsMerchantLevelCap = cap;
        metadata.AdditionalData.DarknessFallsMerchantSealId = sealId;
        metadata.AdditionalData.DarknessFallsMerchantSourceItemId = sourceItemId;
        item.ItemData.SetMetadata(metadata);
        return item;
    }
}
