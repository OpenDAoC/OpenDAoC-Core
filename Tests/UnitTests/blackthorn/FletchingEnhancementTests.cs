using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.ServerProperties;

namespace Blackthorn.UnitTests;

public sealed class FletchingEnhancementTests
{
    public FletchingEnhancementTests()
    {
        Properties.ENHANCE_ITEM_LEVEL_MAX = 49;
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanEnhanceItem_AllowsWeaponcraftAfterItemIsSpellcraftEnhanced()
    {
        WeaponCrafting weaponCrafting = new();
        TestCraftingPlayer player = CreateTestPlayer(eCraftingSkill.WeaponCrafting);
        DbInventoryItem item = CreateTestHammer(new DbItemData
        {
            HasSpellcraftEnhancement = true,
            ItemLevelPreEnhancement = 10
        });

        EnhancementError? error = weaponCrafting.CanEnhanceItem(player, item, eCraftingSkill.WeaponCrafting, true);

        Assert.Null(error);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanEnhanceItem_AllowsWeaponcraftAfterCompletedSpellcraftEnhancement()
    {
        WeaponCrafting weaponCrafting = new();
        TestCraftingPlayer player = CreateTestPlayer(eCraftingSkill.WeaponCrafting);
        ItemMetadata metadata = new();
        metadata.AdditionalData.CompletedEnhancementTypes.Add((int)eCraftingSkill.SpellCrafting);
        DbItemData itemData = new()
        {
            HasSpellcraftEnhancement = true,
            QualityAssessmentCompleted = true
        };
        itemData.SetMetadata(metadata);
        DbInventoryItem item = CreateTestHammer(itemData);

        EnhancementError? error = weaponCrafting.CanEnhanceItem(player, item, eCraftingSkill.WeaponCrafting, true);

        Assert.Null(error);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanEnhanceItem_BlocksSecondWeaponcraftEnhancement()
    {
        WeaponCrafting weaponCrafting = new();
        TestCraftingPlayer player = CreateTestPlayer(eCraftingSkill.WeaponCrafting);
        DbInventoryItem item = CreateTestHammer(new DbItemData
        {
            BaseEnhancementType = (int)eCraftingSkill.WeaponCrafting
        });

        EnhancementError? error = weaponCrafting.CanEnhanceItem(player, item, eCraftingSkill.WeaponCrafting, true);

        Assert.NotNull(error);
        Assert.Equal(eEnhancementError.AlreadyEnhanced.GetStringValue(), error.Error);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanEnhanceItem_AllowsSpellcraftAfterFletchingEnhancement()
    {
        SpellCrafting spellCrafting = new();
        TestCraftingPlayer player = CreateTestPlayer(eCraftingSkill.SpellCrafting);
        DbInventoryItem item = CreateTestBow(new DbItemData
        {
            BaseEnhancementType = (int)eCraftingSkill.Fletching,
            ItemLevelPreEnhancement = 40
        });

        EnhancementError? error = spellCrafting.CanEnhanceItem(
            player,
            item,
            eCraftingSkill.SpellCrafting,
            true);

        Assert.Null(error);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanEnhanceItem_AllowsFletchingAfterCompletedAlchemyEnhancement()
    {
        Fletching fletching = new();
        TestCraftingPlayer player = CreateTestPlayer(eCraftingSkill.Fletching);
        DbInventoryItem item = CreateTestBow(new DbItemData
        {
            HasAlchemyEnhancement = true,
            QualityAssessmentCompleted = true,
            ItemLevelPreEnhancement = 47
        });
        item.ProcSpellID = 100174;

        EnhancementError? error = fletching.CanEnhanceItem(player, item, eCraftingSkill.Fletching, true);

        Assert.Null(error);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnhanceOptions_BuildsBaseMaterialPreviewAfterAlchemyEnhancement()
    {
        DbInventoryItem item = CreateTestBow(new DbItemData
        {
            HasAlchemyEnhancement = true,
            QualityAssessmentCompleted = true,
            ItemLevelPreEnhancement = 47
        });

        Assert.True(ShouldBuildBaseMaterialPreview(item));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnhanceItem_DoesNotApplyQualityAssessmentRewardsImmediately()
    {
        Fletching fletching = new();
        DbItemUnique unique = new(new DbItemTemplate
        {
            Id_nb = "test_fletching_bow",
            Name = "test fletching bow",
            MaxCount = 1,
            Object_Type = (int)eObjectType.Longbow,
            Level = 10,
            Quality = 94
        });
        EnhancementPreview preview = new()
        {
            LevelIncrease = 3,
            QualityIncrease = 3
        };

        EnhancementResult result = fletching.EnhanceItem(null!, null!, preview, unique, null!);

        Assert.NotNull(result);
        Assert.Equal(10, unique.Level);
        Assert.Equal(94, unique.Quality);
    }

    private static DbInventoryItem CreateTestHammer(DbItemData itemData)
    {
        return new DbInventoryItem
        {
            Id_nb = "test_weaponcraft_hammer",
            Name = "test weaponcraft hammer",
            Description = string.Empty,
            MaxCount = 1,
            Object_Type = (int)eObjectType.Hammer,
            Item_Type = (int)eInventorySlot.TwoHandWeapon,
            Level = 10,
            Quality = 94,
            ItemData = itemData
        };
    }

    private static DbInventoryItem CreateTestBow(DbItemData itemData)
    {
        return new DbInventoryItem
        {
            Id_nb = "test_fletching_bow",
            Name = "test fletching bow",
            Description = string.Empty,
            MaxCount = 1,
            Object_Type = (int)eObjectType.Longbow,
            Item_Type = (int)eInventorySlot.TwoHandWeapon,
            Level = 47,
            Quality = 99,
            ItemData = itemData
        };
    }

    private static bool ShouldBuildBaseMaterialPreview(DbInventoryItem item)
    {
        MethodInfo method = typeof(EnhanceItem).GetMethod(
            "ShouldBuildBaseMaterialPreview",
            BindingFlags.Static | BindingFlags.NonPublic)!;

        return (bool)method.Invoke(null, new object[] { item })!;
    }

    private static TestCraftingPlayer CreateTestPlayer(eCraftingSkill mainCraft)
    {
        TestCraftingPlayer player = (TestCraftingPlayer)RuntimeHelpers.GetUninitializedObject(typeof(TestCraftingPlayer));
        typeof(GamePlayer).GetField("m_craftingPrimarySkill", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(player, mainCraft);
        return player;
    }

    private sealed class TestCraftingPlayer : GamePlayer
    {
        public TestCraftingPlayer() : base(
            null!,
            new DbCoreCharacter
            {
                AccountName = "test_account",
                Name = "test_player"
            })
        {
        }

        public override int GetCraftingSkillValue(eCraftingSkill skill)
        {
            return 1000;
        }
    }
}
