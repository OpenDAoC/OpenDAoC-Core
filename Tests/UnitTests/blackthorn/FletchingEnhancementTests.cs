using System.Reflection;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class FletchingEnhancementTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void CanEnhanceItem_AllowsWeaponcraftAfterItemIsSpellcraftEnhanced()
    {
        SpellCrafting spellCrafting = new();
        WeaponCrafting weaponCrafting = new();
        TestCraftingPlayer player = new();
        DbInventoryItem item = CreateTestHammer(new DbItemData());
        GameInventoryItem liveItem = new(item);
        DbItemUnique unique = BTUtils.GetOrCreateItemUnique(liveItem);

        DbItemData spellcraftEnhancedData = CreateEnhancedItemData(
            spellCrafting,
            unique,
            player,
            player,
            item.ItemData,
            liveItem);

        Assert.True(spellcraftEnhancedData.HasSpellcraftEnhancement);
        Assert.Equal(0, spellcraftEnhancedData.BaseEnhancementType);

        item.ItemData = spellcraftEnhancedData;

        EnhancementError? error = weaponCrafting.CanEnhanceItem(player, item, eCraftingSkill.WeaponCrafting);

        Assert.Null(error);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanEnhanceItem_AllowsWeaponcraftAfterCompletedSpellcraftEnhancement()
    {
        WeaponCrafting weaponCrafting = new();
        TestCraftingPlayer player = new();
        ItemMetadata metadata = new();
        metadata.AdditionalData.CompletedEnhancementTypes.Add((int)eCraftingSkill.SpellCrafting);
        DbItemData itemData = new()
        {
            HasSpellcraftEnhancement = true,
            QualityAssessmentCompleted = true
        };
        itemData.SetMetadata(metadata);
        DbInventoryItem item = CreateTestHammer(itemData);

        EnhancementError? error = weaponCrafting.CanEnhanceItem(player, item, eCraftingSkill.WeaponCrafting);

        Assert.Null(error);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanEnhanceItem_BlocksSecondWeaponcraftEnhancement()
    {
        WeaponCrafting weaponCrafting = new();
        TestCraftingPlayer player = new();
        DbInventoryItem item = CreateTestHammer(new DbItemData
        {
            BaseEnhancementType = (int)eCraftingSkill.WeaponCrafting
        });

        EnhancementError? error = weaponCrafting.CanEnhanceItem(player, item, eCraftingSkill.WeaponCrafting);

        Assert.NotNull(error);
        Assert.Equal(eEnhancementError.AlreadyEnhanced.GetStringValue(), error.Error);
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

    private static DbItemData CreateEnhancedItemData(
        AbstractCraftingSkill craftingSkill,
        DbItemUnique originalItem,
        GamePlayer enhancer,
        GamePlayer targetPlayer,
        DbItemData itemDataToCopy,
        GameInventoryItem inventoryItem)
    {
        MethodInfo method = typeof(AbstractCraftingSkill).GetMethod(
            "CreateEnhancedItemData",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        return (DbItemData)method.Invoke(
            craftingSkill,
            new object[] { originalItem, enhancer, targetPlayer, itemDataToCopy, inventoryItem })!;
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
