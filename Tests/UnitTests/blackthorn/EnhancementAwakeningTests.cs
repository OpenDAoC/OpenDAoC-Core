using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.ServerProperties;

namespace Blackthorn.UnitTests;

public sealed class EnhancementAwakeningTests
{
    public EnhancementAwakeningTests()
    {
        Properties.ENHANCE_ITEM_LEVEL_MAX = 49;
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(74, 0, 0)]
    [InlineData(74, 1, 25)]
    [InlineData(74, 2, 49)]
    [InlineData(74, 3, 74)]
    [InlineData(74, 4, 74)]
    [InlineData(2, 1, 1)]
    [InlineData(1, 1, 0)]
    [InlineData(1, 3, 1)]
    public void GetAwakenedValue_UnlocksAThirdPerStep(int fullValue, int step, int expected)
    {
        Assert.Equal(expected, QualityAssessmentService.GetAwakenedValue(fullValue, step));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(1.5, 1, 0.5)]
    [InlineData(1.5, 2, 1.0)]
    [InlineData(1.5, 3, 1.5)]
    [InlineData(0.5, 0, 0)]
    public void GetAwakenedValue_ScalesFractionalPassives(double fullValue, int step, double expected)
    {
        Assert.Equal(expected, QualityAssessmentService.GetAwakenedValue(fullValue, step), 3);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetAwakeningProgress_ReportsStepFromSharedProgress()
    {
        DbItemData itemData = new()
        {
            BaseEnhancementType = (int)eCraftingSkill.WeaponCrafting,
            ItemLevelPreEnhancement = 40,
            QualityAssessmentXP = 80 * 100
        };

        (int step, int points, int pointsNeeded) = QualityAssessmentService.GetAwakeningProgress(itemData);

        Assert.Equal(2, step);
        Assert.Equal(80, points);
        Assert.Equal(120, pointsNeeded);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetAwakeningStep_IsFullOnceCompletedAndZeroWithoutEnhancement()
    {
        Assert.Equal(QualityAssessmentService.AwakeningSteps, QualityAssessmentService.GetAwakeningStep(new DbItemData
        {
            HasAlchemyEnhancement = true,
            ItemLevelPreEnhancement = 20,
            QualityAssessmentCompleted = true
        }));
        Assert.Equal(0, QualityAssessmentService.GetAwakeningStep(new DbItemData { QualityAssessmentXP = 99999 }));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ChooseEnhancementProcType_IsStableForTheSameItem()
    {
        string first = Alchemy.ChooseEnhancementProcType((int)eObjectType.Longbow, "item-object-id-1");

        for (int i = 0; i < 10; i++)
            Assert.Equal(first, Alchemy.ChooseEnhancementProcType((int)eObjectType.Longbow, "item-object-id-1"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ChooseEnhancementProcType_PicksFromTheItemsPool()
    {
        string[] armorPool = ["Melee Health Buffer", "Heal", "DoT", "Lifedrain"];
        string[] weaponPool = ["Cold DD", "Heat DD", "Spirit DD", "Energy DD", "DoT", "Lifedrain"];
        HashSet<string> seenWeaponProcs = new();

        for (int i = 0; i < 200; i++)
        {
            Assert.Contains(Alchemy.ChooseEnhancementProcType((int)eObjectType.Plate, $"armor-{i}"), armorPool);
            string weaponProc = Alchemy.ChooseEnhancementProcType((int)eObjectType.Blades, $"weapon-{i}");
            Assert.Contains(weaponProc, weaponPool);
            seenWeaponProcs.Add(weaponProc);
        }

        // Different items still get different procs.
        Assert.True(seenWeaponProcs.Count > 1);
        Assert.Equal(string.Empty, Alchemy.ChooseEnhancementProcType((int)eObjectType.Magical, "ring"));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(-4, 60)]
    [InlineData(0, 60)]
    [InlineData(2, 43)]
    public void GetEnhancementProcValue_OnlyReducesForUnderSkilledEnhancers(int effectiveTierDifference, int expected)
    {
        // Level 40 weapon: a cold blast is 1.5 x level.
        Assert.Equal(expected, Alchemy.GetEnhancementProcValue((int)eObjectType.Blades, 40, "Cold DD", effectiveTierDifference));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetEnhancementProcValue_StaysWithinTheGeneratedProcSpells()
    {
        for (int level = 1; level <= 49; level++)
        {
            int value = Alchemy.GetEnhancementProcValue((int)eObjectType.Plate, level, "Melee Health Buffer", -4);
            Assert.InRange(value, 1, Alchemy.MaxEnhancementProcValue);
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ResultText_DescribesExactlyWhatTheInfusionGrants()
    {
        EnhancementPreviewResponse alchemy = new()
        {
            Skill = eCraftingSkill.Alchemy,
            Preview = new EnhancementPreview { procName = "Cold Blast", procValue = 60 }
        };
        EnhancementPreviewResponse spellcraft = new()
        {
            Skill = eCraftingSkill.SpellCrafting,
            Preview = new EnhancementPreview { spellcraftSpellName = "Health Regeneration", statToAdd = "weakest main stat", statToAddValue = 30 }
        };
        EnhancementPreviewResponse forge = new()
        {
            Skill = eCraftingSkill.WeaponCrafting,
            Preview = new EnhancementPreview { LevelIncrease = 3, QualityIncrease = 3 }
        };

        Assert.Equal("Cold Blast proc · 60", alchemy.ResultText);
        Assert.Equal("Health Regeneration · up to +30 to your weakest main stat", spellcraft.ResultText);
        Assert.Equal("+3 levels · +3% quality", forge.ResultText);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(2, 1, "+2 levels · +1% quality")]
    [InlineData(1, 0, "+1 level")]
    [InlineData(0, 2, "+2% quality")]
    [InlineData(0, 0, "Already at the level and quality limits")]
    public void ResultText_ShowsOnlyTheGainLeftUnderTheCaps(int levels, int quality, string expected)
    {
        EnhancementPreviewResponse forge = new()
        {
            Skill = eCraftingSkill.WeaponCrafting,
            Preview = new EnhancementPreview { LevelIncrease = levels, QualityIncrease = quality }
        };

        Assert.Equal(expected, forge.ResultText);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanEnhanceItem_AllowsAlchemyOnTopOfSpellcraft()
    {
        DbInventoryItem item = CreateTestHammer(new DbItemData
        {
            HasSpellcraftEnhancement = true,
            ItemLevelPreEnhancement = 10
        });

        Assert.Null(new Alchemy().CanEnhanceItem(CreateTestPlayer(eCraftingSkill.Alchemy), item, eCraftingSkill.Alchemy, true));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanEnhanceItem_AllowsSpellcraftOnTopOfForgeAndAlchemy()
    {
        DbInventoryItem item = CreateTestHammer(new DbItemData
        {
            BaseEnhancementType = (int)eCraftingSkill.WeaponCrafting,
            HasAlchemyEnhancement = true,
            ItemLevelPreEnhancement = 10
        });

        Assert.Null(new SpellCrafting().CanEnhanceItem(CreateTestPlayer(eCraftingSkill.SpellCrafting), item, eCraftingSkill.SpellCrafting, true));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanEnhanceItem_OnlyAllowsTheEnhancersMainCraft()
    {
        DbInventoryItem item = CreateTestHammer(new DbItemData { ItemLevelPreEnhancement = 10 });

        EnhancementError? error = new Alchemy().CanEnhanceItem(CreateTestPlayer(eCraftingSkill.WeaponCrafting), item, eCraftingSkill.Alchemy, true);

        Assert.NotNull(error);
        Assert.Equal(new EnhancementError_NotMainCraft(eCraftingSkill.Alchemy).Error, error.Error);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanEnhanceItem_StillBlocksTheSameEnhancementTwice()
    {
        DbInventoryItem item = CreateTestHammer(new DbItemData
        {
            HasSpellcraftEnhancement = true,
            ItemLevelPreEnhancement = 10
        });

        EnhancementError? error = new SpellCrafting().CanEnhanceItem(CreateTestPlayer(eCraftingSkill.SpellCrafting), item, eCraftingSkill.SpellCrafting, true);

        Assert.NotNull(error);
        Assert.Equal(eEnhancementError.AlreadyEnhanced.GetStringValue(), error.Error);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(40, 30)]
    [InlineData(48, 36)]
    [InlineData(1, 1)]
    public void AdaptiveStat_FullValueScalesWithItemLevel(int itemLevel, int expected)
    {
        Assert.Equal(expected, SpellcraftAdaptiveStat.GetFullValue(itemLevel));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 0)]
    [InlineData(1, 10)]
    [InlineData(2, 20)]
    [InlineData(3, 30)]
    public void AdaptiveStat_GrowsWithAwakeningSteps(int step, int expected)
    {
        Assert.Equal(expected, SpellcraftAdaptiveStat.GetCurrentValue(CreateSpellcraftItem(step, "damage_add")));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AdaptiveStat_LeavesOlderSpellcraftItemsAlone()
    {
        Assert.Equal(0, SpellcraftAdaptiveStat.GetCurrentValue(CreateSpellcraftItem(null, "damage_add")));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Metadata_KeepsInfusionAndStepFields()
    {
        ItemMetadata metadata = new();
        metadata.AdditionalData.ForgeStepsApplied = 2;
        metadata.AdditionalData.SpellcraftStepsApplied = 1;
        metadata.AdditionalData.AlchemyStepsApplied = 0;
        metadata.AdditionalData.AlchemyProcType = "Cold DD";
        metadata.AdditionalData.AlchemyProcValue = 60;
        metadata.AdditionalData.InfusionSeed = "seed";
        DbItemData itemData = new();

        itemData.SetMetadata(metadata);
        ItemMetadataAdditionalData stored = itemData.GetMetadata().AdditionalData;

        Assert.Equal(2, stored.ForgeStepsApplied);
        Assert.Equal(1, stored.SpellcraftStepsApplied);
        Assert.Equal(0, stored.AlchemyStepsApplied);
        Assert.Equal("Cold DD", stored.AlchemyProcType);
        Assert.Equal(60, stored.AlchemyProcValue);
        Assert.Equal("seed", stored.InfusionSeed);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Metadata_LeavesStepsUnsetOnItemsEnhancedBeforeAwakening()
    {
        DbItemData itemData = new();
        itemData.SetMetadata(new ItemMetadata());

        Assert.Null(itemData.GetMetadata().AdditionalData.ForgeStepsApplied);
        Assert.Null(itemData.GetMetadata().AdditionalData.SpellcraftStepsApplied);
        Assert.Null(itemData.GetMetadata().AdditionalData.AlchemyStepsApplied);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(null, 1.5)]
    [InlineData(3, 1.5)]
    [InlineData(2, 1.0)]
    [InlineData(1, 0.5)]
    public void SpellcraftPassive_GrowsWithAwakeningSteps(int? infuseSteps, double expectedDamage)
    {
        DbInventoryItem item = CreateSpellcraftItem(infuseSteps, "damage_add");

        List<Spell> spells = SpellCrafting.GetSpellcraftEnhancementSpells(item);

        Assert.Equal(expectedDamage, Assert.Single(spells).Damage, 3);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SpellcraftPassive_IsInactiveBeforeTheFirstStep()
    {
        Assert.Empty(SpellCrafting.GetSpellcraftEnhancementSpells(CreateSpellcraftItem(0, "damage_add")));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SpellcraftPassive_UnsplittableRegenUnlocksAtTheLastStep()
    {
        Assert.Empty(SpellCrafting.GetSpellcraftEnhancementSpells(CreateSpellcraftItem(2, "power_regen")));
        Assert.Single(SpellCrafting.GetSpellcraftEnhancementSpells(CreateSpellcraftItem(3, "power_regen")));
    }

    private static DbInventoryItem CreateSpellcraftItem(int? infuseSteps, string passiveKey)
    {
        ItemMetadata metadata = new();
        metadata.AdditionalData.SpellcraftEnhancementTier = 3;
        metadata.AdditionalData.SpellcraftEnhancementPassive = passiveKey;
        metadata.AdditionalData.SpellcraftStepsApplied = infuseSteps;
        DbItemData itemData = new()
        {
            HasSpellcraftEnhancement = true,
            ItemLevelPreEnhancement = 40
        };
        itemData.SetMetadata(metadata);

        DbInventoryItem item = CreateTestHammer(itemData);
        item.Level = 40;
        return item;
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
