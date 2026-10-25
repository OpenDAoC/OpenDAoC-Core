using DOL.Database;
using DOL.GS;
using System.Reflection;

namespace Blackthorn.UnitTests;

public sealed class PatternCompatibilityTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void BasePattern_RejectsRefundableItems()
    {
        var pattern = new BlackthornPattern();
        var target = CreateEquippableItem();
        target.Level = 45;
        target.DropsInGame = false;
        target.IsCrafted = false;
        target.UTemplate_Id = string.Empty;
        target.Name = "Refundable Sword";

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.False(canApply);
        Assert.Equal("This pattern cannot be applied to items that can be refunded for points.", failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BasePattern_RejectsNonEquippableItems()
    {
        var pattern = new BlackthornPattern();
        var target = new DbInventoryItem
        {
            Item_Type = (int)eInventorySlot.FirstBackpack
        };

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.False(canApply);
        Assert.Equal("This pattern can only be applied to equippable items.", failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BasePattern_RejectsPatternTargets()
    {
        var pattern = new BlackthornPattern();
        var target = CreateEquippableItem();
        target.PackageID = "BTPatterns";

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.False(canApply);
        Assert.Equal("Patterns cannot be applied to other patterns.", failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void LevelAndMasterpiecePatterns_RejectPatternTargets()
    {
        BlackthornPattern[] patterns =
        [
            new BlackthornPattern_Level50(),
            new BlackthornPattern_Level51(),
            new BlackthornPattern_Masterpiece()
        ];
        var target = CreateEquippableItem();
        target.PackageID = "BTPatterns";
        target.Level = 50;
        target.Quality = 99;

        foreach (BlackthornPattern pattern in patterns)
        {
            bool canApply = pattern.CanApplyToItem(target, out string failureReason);

            Assert.False(canApply);
            Assert.Equal("Patterns cannot be applied to other patterns.", failureReason);
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SpeedPattern_AllowsLeftAxeForLeftHandAxePattern()
    {
        var pattern = new BlackthornPattern_Speed
        {
            Item_Type = (int)eInventorySlot.LeftHandWeapon,
            Object_Type = (int)eObjectType.Axe
        };
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.LeftHandWeapon;
        target.Object_Type = (int)eObjectType.LeftAxe;

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.True(canApply);
        Assert.Equal(string.Empty, failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SpeedPattern_RejectsWrongWeaponSlot()
    {
        var pattern = new BlackthornPattern_Speed
        {
            Item_Type = (int)eInventorySlot.RightHandWeapon,
            Object_Type = (int)eObjectType.Sword
        };
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.LeftHandWeapon;
        target.Object_Type = (int)eObjectType.Sword;

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.False(canApply);
        Assert.Equal("This speed pattern is only for right hand items.", failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SpeedPattern_AllowsHandToHandInEitherWeaponHand()
    {
        var pattern = new BlackthornPattern_Speed
        {
            Item_Type = (int)eInventorySlot.LeftHandWeapon,
            Object_Type = (int)eObjectType.HandToHand
        };
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.RightHandWeapon;
        target.Object_Type = (int)eObjectType.HandToHand;

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.True(canApply);
        Assert.Equal(string.Empty, failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SpeedPattern_DescribesHandToHandAsEitherHand()
    {
        var pattern = new BlackthornPattern_Speed
        {
            Item_Type = (int)eInventorySlot.LeftHandWeapon,
            Object_Type = (int)eObjectType.HandToHand
        };

        string description = pattern.GetCompatibilityDescription();

        Assert.Equal("Can be applied only to hand-to-hand weapons in either hand slot.", description);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RechargePattern_RejectsFullyChargedItems()
    {
        var pattern = new BlackthornRecharge { Charges = 100 };
        var target = CreateEquippableItem();
        target.MaxCharges = 10;
        target.Charges = 10;
        target.MaxCharges1 = 0;
        target.Charges1 = 0;
        target.Id_nb = "charged_sword";

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.False(canApply);
        Assert.Equal("This item already has maximum charges.", failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RechargePattern_RejectsExhaustedStone()
    {
        var pattern = new BlackthornRecharge { Charges = 0 };
        var target = CreateEquippableItem();
        target.MaxCharges = 10;
        target.Charges = 0;

        Assert.False(pattern.CanApplyToItem(target, out string failureReason));
        Assert.Equal("This recharge stone has no charges left.", failureReason);
    }

    [Theory]
    [InlineData(0, 10, 0, 0)]
    [InlineData(10, 10, 0, 5)]
    [Trait("Category", "Unit")]
    public void RechargePattern_AllowsDepletedChargeSlot(int charges, int maxCharges, int charges1, int maxCharges1)
    {
        var pattern = new BlackthornRecharge { Charges = 100 };
        var target = CreateEquippableItem();
        target.Charges = charges;
        target.MaxCharges = maxCharges;
        target.Charges1 = charges1;
        target.MaxCharges1 = maxCharges1;

        Assert.True(pattern.CanApplyToItem(target, out string failureReason));
        Assert.Equal(string.Empty, failureReason);
        Assert.False(PatternApplicationPreflight.RequiresEmptyBackpackSlot(pattern, target));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SkinPattern_RejectsMismatchedOneHandedDamageType()
    {
        var pattern = new BlackthornPattern_Skin
        {
            Item_Type = (int)eInventorySlot.RightHandWeapon,
            Type_Damage = (int)eDamageType.Crush
        };
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.RightHandWeapon;
        target.Object_Type = (int)eObjectType.Sword;
        target.Type_Damage = (int)eDamageType.Slash;

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.False(canApply);
        Assert.Equal("This weapon skin requires a Crush weapon.", failureReason);
    }

    [Theory]
    [InlineData(eInventorySlot.RightHandWeapon, eDamageType.Slash)]
    [InlineData(eInventorySlot.LeftHandWeapon, eDamageType.Slash)]
    [InlineData(eInventorySlot.RightHandWeapon, eDamageType.Crush)]
    [InlineData(eInventorySlot.LeftHandWeapon, eDamageType.Crush)]
    [Trait("Category", "Unit")]
    public void SkinPattern_AllowsHandToHandWithoutPatternDamageType(eInventorySlot slot, eDamageType damageType)
    {
        var pattern = new BlackthornPattern_Skin
        {
            Object_Type = (int)eObjectType.HandToHand,
            Item_Type = (int)eInventorySlot.LeftHandWeapon,
            Type_Damage = 0
        };
        var target = CreateEquippableItem();
        target.Object_Type = (int)eObjectType.HandToHand;
        target.Item_Type = (int)slot;
        target.Type_Damage = (int)damageType;

        Assert.True(pattern.CanApplyToItem(target, out string failureReason));
        Assert.Empty(failureReason);
        Assert.Equal("Can be applied only to hand-to-hand weapons in either hand slot.", pattern.GetCompatibilityDescription());
    }

    [Theory]
    [InlineData(eObjectType.HandToHand, eObjectType.Sword, eInventorySlot.RightHandWeapon)]
    [InlineData(eObjectType.Sword, eObjectType.HandToHand, eInventorySlot.LeftHandWeapon)]
    [InlineData(eObjectType.HandToHand, eObjectType.HandToHand, eInventorySlot.TwoHandWeapon)]
    [Trait("Category", "Unit")]
    public void SkinPattern_RejectsIncompatibleHandToHandSkins(eObjectType patternType, eObjectType targetType, eInventorySlot slot)
    {
        var pattern = new BlackthornPattern_Skin
        {
            Object_Type = (int)patternType,
            Item_Type = (int)eInventorySlot.RightHandWeapon,
            Type_Damage = (int)eDamageType.Slash
        };
        var target = CreateEquippableItem();
        target.Object_Type = (int)targetType;
        target.Item_Type = (int)slot;
        target.Type_Damage = (int)eDamageType.Slash;

        Assert.False(pattern.CanApplyToItem(target, out string failureReason));
        Assert.Equal("Hand-to-hand weapon skins can only be applied to hand-to-hand weapons in either hand slot.", failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SkinPattern_RequiresMatchingArmorObjectType()
    {
        var pattern = new BlackthornPattern_Skin
        {
            Item_Type = (int)eInventorySlot.TorsoArmor,
            Object_Type = (int)eObjectType.Leather
        };
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.TorsoArmor;
        target.Object_Type = (int)eObjectType.Scale;

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.False(canApply);
        Assert.Contains("This skin pattern is for Leather and cannot be applied to", failureReason);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(eObjectType.Axe)]
    [InlineData(eObjectType.Sword)]
    [InlineData(eObjectType.Hammer)]
    public void DroppedTwoHandedSkinPattern_AcceptsMidgardTwoHandedWeapons(eObjectType weaponType)
    {
        // Production drop templates use Object_Type 0 for generic two-handed skins.
        var pattern = new BlackthornPattern_Skin
        {
            Item_Type = (int)eInventorySlot.TwoHandWeapon,
            Object_Type = 0
        };
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.TwoHandWeapon;
        target.Object_Type = (int)weaponType;

        Assert.True(pattern.CanApplyToItem(target, out string failureReason), failureReason);

        target.Item_Type = (int)eInventorySlot.RightHandWeapon;
        Assert.False(pattern.CanApplyToItem(target, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SkinPattern_UsesConcreteOrGenericTwoHandedObjectType()
    {
        eObjectType[] concreteTypes =
        [
            eObjectType.Staff,
            eObjectType.CelticSpear,
            eObjectType.PolearmWeapon,
            eObjectType.LargeWeapons,
            eObjectType.MaulerStaff
        ];

        foreach (eObjectType targetType in concreteTypes)
        {
            var target = CreateEquippableItem();
            target.Item_Type = (int)eInventorySlot.TwoHandWeapon;
            target.Object_Type = (int)targetType;

            var matchingPattern = new BlackthornPattern_Skin
            {
                Item_Type = (int)eInventorySlot.TwoHandWeapon,
                Object_Type = (int)targetType
            };
            var genericPattern = new BlackthornPattern_Skin
            {
                Item_Type = (int)eInventorySlot.TwoHandWeapon,
                Object_Type = (int)eObjectType.TwoHandedWeapon
            };

            Assert.True(matchingPattern.CanApplyToItem(target, out _), $"Matching {targetType} pattern should apply.");
            Assert.True(genericPattern.CanApplyToItem(target, out _), $"Generic two-handed pattern should apply to {targetType}.");

            foreach (eObjectType otherType in concreteTypes)
            {
                if (otherType == targetType)
                    continue;

                var mismatchedPattern = new BlackthornPattern_Skin
                {
                    Item_Type = (int)eInventorySlot.TwoHandWeapon,
                    Object_Type = (int)otherType
                };

                Assert.False(
                    mismatchedPattern.CanApplyToItem(target, out _),
                    $"{otherType} pattern must not apply to {targetType}.");
            }
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SkinPattern_AllowsItemWithSpeedPatternFlag()
    {
        var pattern = new BlackthornPattern_Skin
        {
            Item_Type = (int)eInventorySlot.RightHandWeapon,
            Type_Damage = (int)eDamageType.Slash
        };
        var target = CreateEquippableItem();
        target.Flags = (int)eItemFlags.MinusOneSpeedApplication;
        target.Type_Damage = (int)eDamageType.Slash;

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.True(canApply);
        Assert.Equal(string.Empty, failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ItemCopyHelper_PreservesReforgeAndMutableItemState()
    {
        var sourceTemplate = new DbItemTemplate
        {
            Id_nb = "source_weapon",
            Name = "Source Weapon",
            Object_Type = (int)eObjectType.Sword,
            MaxCount = 1,
            ProcChance = 10
        };
        var source = new DbInventoryItem(sourceTemplate)
        {
            ProcChance = 11,
            ProcSpellID = 123,
            ProcSpellID1 = 124,
            SpellID = 456,
            SpellID1 = 457,
            Charges = 3,
            MaxCharges = 7,
            Charges1 = 2,
            MaxCharges1 = 6,
            Quality = 99,
            Level = 50,
            SPD_ABS = 42,
            DPS_AF = 165,
            Bonus1Type = (int)eProperty.Strength,
            Bonus1 = 15,
            Bonus10Type = (int)eProperty.Resist_Heat,
            Bonus10 = 5
        };
        var destination = new DbItemUnique(new DbItemTemplate
        {
            Id_nb = "destination_weapon",
            Name = "Destination Weapon",
            Object_Type = (int)eObjectType.Sword,
            MaxCount = 1,
            ProcChance = 10
        });

        BlackthornPatternItemCopyHelper.CopyItemProperties(source, destination);

        Assert.Equal(11, destination.ProcChance);
        Assert.Equal(123, destination.ProcSpellID);
        Assert.Equal(124, destination.ProcSpellID1);
        Assert.Equal(456, destination.SpellID);
        Assert.Equal(457, destination.SpellID1);
        Assert.Equal(3, destination.Charges);
        Assert.Equal(7, destination.MaxCharges);
        Assert.Equal(2, destination.Charges1);
        Assert.Equal(6, destination.MaxCharges1);
        Assert.Equal(99, destination.Quality);
        Assert.Equal(50, destination.Level);
        Assert.Equal(42, destination.SPD_ABS);
        Assert.Equal(165, destination.DPS_AF);
        Assert.Equal((int)eProperty.Strength, destination.Bonus1Type);
        Assert.Equal(15, destination.Bonus1);
        Assert.Equal((int)eProperty.Resist_Heat, destination.Bonus10Type);
        Assert.Equal(5, destination.Bonus10);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SkinPreviewOptions_UseConcreteOneHandedWeaponObjectType()
    {
        var target = CreateEquippableItem();
        target.Object_Type = (int)eObjectType.Sword;
        target.Type_Damage = (int)eDamageType.Slash;
        var swordOption = CreateSkinVendorItem((int)eObjectType.Sword);

        bool matches = InvokeSkinOptionMatchesTarget(
            swordOption,
            target);

        Assert.True(matches);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SkinPreviewOptions_UseConcreteTwoHandedWeaponObjectType()
    {
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.TwoHandWeapon;
        target.Object_Type = (int)eObjectType.Hammer;
        target.Type_Damage = (int)eDamageType.Crush;
        var hammerOption = CreateSkinVendorItem((int)eObjectType.Hammer);

        bool matches = InvokeSkinOptionMatchesTarget(
            hammerOption,
            target);

        Assert.True(matches);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SkinPreviewOptions_UseTargetObjectTypeForCelticSpears()
    {
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.TwoHandWeapon;
        target.Object_Type = (int)eObjectType.CelticSpear;
        var celticSpearOption = CreateSkinVendorItem((int)eObjectType.CelticSpear);
        var staffOption = CreateSkinVendorItem((int)eObjectType.Staff);

        bool celticSpearMatches = InvokeSkinOptionMatchesTarget(celticSpearOption, target);
        bool staffMatches = InvokeSkinOptionMatchesTarget(staffOption, target);

        Assert.True(celticSpearMatches);
        Assert.False(staffMatches);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SkinPreviewOptions_RejectArmorSkinForDifferentTargetType()
    {
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.TorsoArmor;
        target.Object_Type = (int)eObjectType.Scale;
        var leatherOption = CreateSkinVendorItem((int)eObjectType.Leather);

        bool matches = InvokeSkinOptionMatchesTarget(leatherOption, target);

        Assert.False(matches);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SkinPreviewOptions_UseConcreteShieldObjectType()
    {
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.LeftHandWeapon;
        target.Object_Type = (int)eObjectType.Shield;
        var shieldOption = CreateSkinVendorItem((int)eObjectType.Shield);

        bool matches = InvokeSkinOptionMatchesTarget(
            shieldOption,
            target);

        Assert.True(matches);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(eObjectType.Longbow, true)]
    [InlineData(eObjectType.RecurveBow, true)]
    [InlineData(eObjectType.CompositeBow, true)]
    [InlineData(eObjectType.Crossbow, false)]
    public void SkinPreviewOptions_ShortbowsUseBowSkinCatalog(eObjectType optionObjectType, bool expected)
    {
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.DistanceWeapon;
        target.Object_Type = (int)eObjectType.Fired;
        var option = CreateSkinVendorItem((int)optionObjectType);

        bool matches = InvokeSkinOptionMatchesTarget(option, target);

        Assert.Equal(expected, matches);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SkinPattern_RejectsMismatchedShieldSize()
    {
        var pattern = new BlackthornPattern_Skin
        {
            Item_Type = (int)eInventorySlot.LeftHandWeapon,
            Object_Type = (int)eObjectType.Shield,
            Type_Damage = 3
        };
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.LeftHandWeapon;
        target.Object_Type = (int)eObjectType.Shield;
        target.Type_Damage = 1;

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.False(canApply);
        Assert.Equal("This skin pattern cannot be applied to shields.", failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GlowPattern_AllowsItemWithSpeedPatternFlag()
    {
        var pattern = new BlackthornPattern_Glow
        {
            SpellID = 1234
        };
        var target = CreateEquippableItem();
        target.Object_Type = (int)eObjectType.Sword;
        target.Flags = (int)eItemFlags.PlusOneSpeedApplication;
        target.Effect = 0;

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.True(canApply);
        Assert.Equal(string.Empty, failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GlowPattern_RejectsDuplicateEffect()
    {
        var pattern = new BlackthornPattern_Glow
        {
            SpellID = 1234
        };
        var target = CreateEquippableItem();
        target.Object_Type = (int)eObjectType.Sword;
        target.Effect = 1234;

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.False(canApply);
        Assert.Equal("This item already has this glow effect.", failureReason);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(eSpellType.DirectDamage, false, 109)]
    [InlineData(eSpellType.DirectDamage, true, 99)]
    [InlineData(eSpellType.Lifedrain, false, 79)]
    [InlineData(eSpellType.DamageOverTime, false, 71)]
    [InlineData(eSpellType.DamageAdd, false, 12.0)]
    [InlineData(eSpellType.DamageShield, false, 9.3)]
    public void PatternHelper_ReturnsExpectedDamageCaps(eSpellType spellType, bool aoe, double expected)
    {
        double result = BlackthornPatternHelper.GetMaxDamageForSpellType(spellType, aoe);

        Assert.Equal(expected, result);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(eSpellType.AblativeArmor, 121)]
    [InlineData(eSpellType.Heal, 99)]
    [InlineData(eSpellType.EnduranceHeal, 91)]
    [InlineData(eSpellType.PowerHeal, 111)]
    [InlineData(eSpellType.CombatSpeedBuff, 27)]
    [InlineData(eSpellType.HealthRegenBuff, 65)]
    [InlineData(eSpellType.DexterityQuicknessDebuff, 63)]
    [InlineData(eSpellType.StrengthConstitutionDebuff, 63)]
    public void PatternHelper_ReturnsExpectedValueCaps(eSpellType spellType, double expected)
    {
        double result = BlackthornPatternHelper.GetMaxValueForSpellType(spellType);

        Assert.Equal(expected, result);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(eSpellType.DirectDamage, false, false, 105)]
    [InlineData(eSpellType.DirectDamage, false, true, 107)]
    [InlineData(eSpellType.DirectDamage, true, false, 95)]
    [InlineData(eSpellType.DirectDamage, true, true, 97)]
    [InlineData(eSpellType.DamageAdd, false, false, 11.8)]
    [InlineData(eSpellType.DamageAdd, false, true, 11.9)]
    [InlineData(eSpellType.AblativeArmor, false, true, 118)]
    [InlineData(eSpellType.CombatSpeedBuff, false, false, 25)]
    [InlineData(eSpellType.CombatSpeedBuff, false, true, 26)]
    public void PatternHelper_GeneratedUpgradeReturnsPatternCap(eSpellType spellType, bool aoe, bool isRare, double expected)
    {
        double result = BlackthornPatternHelper.GenerateUpgradeForSpellType(spellType, isRare, aoe);

        Assert.Equal(expected, result);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(eSpellType.CombatSpeedBuff, false, 24, false, 100)]
    [InlineData(eSpellType.CombatSpeedBuff, false, 25, false, 0)]
    [InlineData(eSpellType.CombatSpeedBuff, false, 24, true, 100)]
    [InlineData(eSpellType.CombatSpeedBuff, false, 25, true, 100)]
    [InlineData(eSpellType.CombatSpeedBuff, false, 26, true, 0)]
    [InlineData(eSpellType.DamageOverTime, false, 68, false, 100)]
    [InlineData(eSpellType.DamageOverTime, false, 68, true, 100)]
    [InlineData(eSpellType.DamageOverTime, false, 69, true, 100)]
    [InlineData(eSpellType.DamageOverTime, false, 70, true, 0)]
    public void PatternHelper_ReturnsTierGateUpgradeSuccessChance(eSpellType spellType, bool aoe, double currentValue, bool isRare, double expected)
    {
        double result = BlackthornPatternHelper.GetUpgradeSuccessChanceForSpellType(
            spellType,
            isRare,
            currentValue,
            aoe);

        Assert.Equal(expected, result);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PatternHelper_CommonAmplificationAddsOneValueAtATime()
    {
        var item = CreateEquippableItem();
        item.ItemData = new DbItemData();
        Spell dropDirectDamage = CreateSpell(990010, "95 DD", eSpellType.DirectDamage, value: 0, durationSeconds: 0, damage: 95);
        Spell oneCommonDirectDamage = CreateSpell(990011, "96 DD", eSpellType.DirectDamage, value: 0, durationSeconds: 0, damage: 96);

        Assert.True(BlackthornPatternHelper.TryGetNextAmplificationValue(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc, dropDirectDamage, isRare: false, out double commonValue, out double addedValue, out int commonSteps));
        Assert.Equal(96, commonValue);
        Assert.Equal(1, addedValue);
        Assert.Equal(1, commonSteps);

        BlackthornPatternHelper.MarkAmplificationContribution(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc, dropDirectDamage, BlackthornPatternHelper.AmplificationMechanic.CommonPattern, addedValue);

        Assert.True(BlackthornPatternHelper.TryGetNextAmplificationValue(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc, oneCommonDirectDamage, isRare: false, out commonValue, out addedValue, out commonSteps));
        Assert.Equal(97, commonValue);
        Assert.Equal(1, addedValue);
        Assert.Equal(1, commonSteps);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PatternHelper_AmplificationPreviewDoesNotRollRareChance()
    {
        var item = CreateEquippableItem();
        item.ItemData = new DbItemData();
        Spell dropDirectDamage = CreateSpell(990014, "95 DD", eSpellType.DirectDamage, value: 0, durationSeconds: 0, damage: 95);

        Assert.True(BlackthornPatternHelper.TryGetAmplificationPreviewValues(
            item,
            BlackthornPatternHelper.AmplificationEffectSlot.Proc,
            dropDirectDamage,
            isRare: true,
            out double currentValue,
            out double guaranteedValue,
            out double rarePlusTwoValue,
            out double rarePlusThreeValue));

        Assert.Equal(95, currentValue);
        Assert.Equal(96, guaranteedValue);
        Assert.Equal(97, rarePlusTwoValue);
        Assert.Equal(0, rarePlusThreeValue);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PatternHelper_NegativePowerHealAmplificationIncreasesPercentRestore()
    {
        var item = CreateEquippableItem();
        item.ItemData = new DbItemData();
        Spell twentyFourPercentRestore = CreateSpell(990020, "24% Power Restore", eSpellType.PowerHeal, value: -24, durationSeconds: 0);
        Spell twentyFivePercentRestore = CreateSpell(990021, "25% Power Restore", eSpellType.PowerHeal, value: -25, durationSeconds: 0);

        WithIndexedSpells([twentyFourPercentRestore, twentyFivePercentRestore], () =>
        {
            Assert.Equal(24, BlackthornPatternHelper.GetAmplificationValue(twentyFourPercentRestore));
            Assert.True(BlackthornPatternHelper.TryGetNextAmplificationValue(
                item,
                BlackthornPatternHelper.AmplificationEffectSlot.Charge,
                twentyFourPercentRestore,
                isRare: false,
                out double amplifiedValue,
                out double addedValue,
                out int steps));

            Assert.Equal(25, amplifiedValue);
            Assert.Equal(1, addedValue);
            Assert.Equal(1, steps);

            Spell? upgradedSpell = BlackthornPatternHelper.GetSpellWithAmplifiedValue(twentyFourPercentRestore, amplifiedValue);
            Assert.NotNull(upgradedSpell);
            Assert.Equal(twentyFivePercentRestore.ID, upgradedSpell.ID);
            Assert.Equal(-25, upgradedSpell.Value);
        });
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PatternHelper_CookingAddsOneTierUpToCookingCap()
    {
        var item = CreateEquippableItem();
        item.ItemData = new DbItemData();
        Spell originalDirectDamage = CreateSpell(990012, "95 DD", eSpellType.DirectDamage, value: 0, durationSeconds: 0, damage: 95);
        Spell cookedDirectDamage = CreateSpell(990013, "97 DD", eSpellType.DirectDamage, value: 0, durationSeconds: 0, damage: 97);

        Assert.True(BlackthornPatternHelper.TryGetCookingAmplificationValue(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc, originalDirectDamage, out double cookedValue, out double addedValue));
        Assert.Equal(97, cookedValue);
        Assert.Equal(2, addedValue);

        BlackthornPatternHelper.MarkAmplificationContribution(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc, originalDirectDamage, BlackthornPatternHelper.AmplificationMechanic.KeepReforge, addedValue);

        Assert.False(BlackthornPatternHelper.TryGetCookingAmplificationValue(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc, cookedDirectDamage, out _, out _));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(95, 101)]
    [InlineData(103, 109)]
    public void PatternHelper_OriginalValueControlsAmplificationCeiling(double originalDamage, double expectedMaxDamage)
    {
        var item = CreateEquippableItem();
        item.ItemData = new DbItemData();
        Spell currentSpell = CreateSpell(990030 + (int)originalDamage, $"{originalDamage} DD", eSpellType.DirectDamage, value: 0, durationSeconds: 0, damage: originalDamage);

        currentSpell = ApplyAmplificationStep(item, currentSpell, BlackthornPatternHelper.AmplificationMechanic.KeepReforge, isRare: false);
        currentSpell = ApplyAmplificationStep(item, currentSpell, BlackthornPatternHelper.AmplificationMechanic.CommonPattern, isRare: false);
        currentSpell = ApplyAmplificationStep(item, currentSpell, BlackthornPatternHelper.AmplificationMechanic.RarePattern, isRare: true);

        Assert.Equal(expectedMaxDamage, BlackthornPatternHelper.GetAmplificationValue(currentSpell));
        Assert.False(BlackthornPatternHelper.TryGetNextAmplificationValue(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc, currentSpell, isRare: false, out _, out _, out _));
        Assert.False(BlackthornPatternHelper.TryGetNextAmplificationValue(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc, currentSpell, isRare: true, out _, out _, out _));
        Assert.False(BlackthornPatternHelper.TryGetCookingAmplificationValue(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc, currentSpell, out _, out _));
    }

    private static Spell ApplyAmplificationStep(DbInventoryItem item, Spell currentSpell, BlackthornPatternHelper.AmplificationMechanic mechanic, bool isRare)
    {
        double targetValue;
        double addedValue;
        if (mechanic == BlackthornPatternHelper.AmplificationMechanic.KeepReforge)
        {
            Assert.True(BlackthornPatternHelper.TryGetCookingAmplificationValue(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc, currentSpell, out targetValue, out addedValue));
        }
        else
        {
            while (BlackthornPatternHelper.TryGetNextAmplificationValue(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc, currentSpell, isRare, out targetValue, out addedValue, out _))
            {
                BlackthornPatternHelper.MarkAmplificationContribution(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc, currentSpell, mechanic, addedValue);
                currentSpell = CreateSpell(990100 + (int)targetValue, $"{targetValue} DD", eSpellType.DirectDamage, value: 0, durationSeconds: 0, damage: targetValue);
            }

            return currentSpell;
        }

        BlackthornPatternHelper.MarkAmplificationContribution(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc, currentSpell, mechanic, addedValue);
        return CreateSpell(990100 + (int)targetValue, $"{targetValue} DD", eSpellType.DirectDamage, value: 0, durationSeconds: 0, damage: targetValue);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SpellAttributeLookup_WithDurationPreservesChargeDuration()
    {
        Spell shortHaste = CreateSpell(1724, "Speed of the Archangel", eSpellType.CombatSpeedBuff, value: 23, durationSeconds: 30);
        Spell longHaste = CreateSpell(1942, "23% Haste 60 sec", eSpellType.CombatSpeedBuff, value: 23, durationSeconds: 60);

        WithIndexedSpells([shortHaste, longHaste], () =>
        {
            Spell result = SkillBase.GetSpellByAttributes(
                eSpellType.CombatSpeedBuff,
                damage: 0,
                value: 23,
                eDamageType.Natural,
                duration: 60000);

            Assert.NotNull(result);
            Assert.Equal(longHaste.ID, result.ID);
            Assert.Equal(60000, result.Duration);
        });
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SpellAttributeLookup_WithTargetPreservesProcOrChargeTarget()
    {
        Spell petDamage = CreateSpell(990001, "Pet Direct Damage", eSpellType.DirectDamage, value: 0, durationSeconds: 0, target: eSpellTarget.PET, damage: 97);
        Spell selfDamage = CreateSpell(990002, "Self Direct Damage", eSpellType.DirectDamage, value: 0, durationSeconds: 0, target: eSpellTarget.SELF, damage: 97);
        Spell petHaste = CreateSpell(990003, "Pet Haste", eSpellType.CombatSpeedBuff, value: 23, durationSeconds: 60, target: eSpellTarget.PET);
        Spell selfHaste = CreateSpell(990004, "Self Haste", eSpellType.CombatSpeedBuff, value: 23, durationSeconds: 60, target: eSpellTarget.SELF);

        WithIndexedSpells([petDamage, selfDamage, petHaste, selfHaste], () =>
        {
            Spell damageResult = SkillBase.GetSpellByAttributes(
                eSpellType.DirectDamage,
                damage: 97,
                value: 0,
                damageType: eDamageType.Natural,
                target: eSpellTarget.SELF);

            Spell valueResult = SkillBase.GetSpellByAttributes(
                eSpellType.CombatSpeedBuff,
                damage: 0,
                value: 23,
                damageType: eDamageType.Natural,
                duration: 60000,
                target: eSpellTarget.SELF);

            Assert.NotNull(damageResult);
            Assert.Equal(selfDamage.ID, damageResult.ID);
            Assert.Equal(eSpellTarget.SELF, damageResult.Target);
            Assert.NotNull(valueResult);
            Assert.Equal(selfHaste.ID, valueResult.ID);
            Assert.Equal(eSpellTarget.SELF, valueResult.Target);
        });
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SpellAttributeLookup_WithRadiusPreservesAoeState()
    {
        Spell singleTargetDamage = CreateSpell(990005, "Single Target Direct Damage", eSpellType.DirectDamage, value: 0, durationSeconds: 0, damage: 97, radius: 0);
        Spell areaDamage = CreateSpell(990006, "Area Direct Damage", eSpellType.DirectDamage, value: 0, durationSeconds: 0, damage: 97, radius: 350);

        WithIndexedSpells([singleTargetDamage, areaDamage], () =>
        {
            Spell result = SkillBase.GetSpellByAttributes(
                eSpellType.DirectDamage,
                damage: 97,
                value: 0,
                damageType: eDamageType.Natural,
                duration: 0,
                target: eSpellTarget.SELF,
                radius: 350);

            Assert.NotNull(result);
            Assert.Equal(areaDamage.ID, result.ID);
            Assert.Equal(350, result.Radius);
        });
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PatternVisualPreviewSlot_UsesActualSlotForEquippedItems()
    {
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.RightHandWeapon;
        target.SlotPosition = (int)eInventorySlot.LeftHandWeapon;

        eInventorySlot result = InvokeGetVisualPreviewSlot(target);

        Assert.Equal(eInventorySlot.LeftHandWeapon, result);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PatternVisualPreviewSlot_UsesItemTypeForBackpackItems()
    {
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.TwoHandWeapon;
        target.SlotPosition = (int)eInventorySlot.FirstBackpack;

        eInventorySlot result = InvokeGetVisualPreviewSlot(target);

        Assert.Equal(eInventorySlot.TwoHandWeapon, result);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExtractedSkin_RejectsAnotherArmorSlot()
    {
        var pattern = new BlackthornPattern_ExtractedSkin(new DbItemUnique
        {
            Item_Type = (int)eInventorySlot.TorsoArmor,
            Object_Type = (int)eObjectType.Scale,
            Emblem = 1234
        });
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.LegsArmor;
        target.Object_Type = (int)eObjectType.Scale;
        target.Model = 50;

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.False(canApply);
        Assert.Contains("taken from a different slot", failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExtractedSkin_AllowsMatchingArmorSlot()
    {
        var pattern = new BlackthornPattern_ExtractedSkin(new DbItemUnique
        {
            Item_Type = (int)eInventorySlot.TorsoArmor,
            Object_Type = (int)eObjectType.Scale,
            Emblem = 1234
        });
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.TorsoArmor;
        target.Object_Type = (int)eObjectType.Scale;
        target.Model = 50;

        Assert.True(pattern.CanApplyToItem(target, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExtractedSkin_RejectsItemThatAlreadyWearsTheAppearance()
    {
        var pattern = new BlackthornPattern_ExtractedSkin(new DbItemUnique
        {
            Item_Type = (int)eInventorySlot.RightHandWeapon,
            Object_Type = (int)eObjectType.Sword,
            Type_Damage = (int)eDamageType.Slash,
            Emblem = 1234
        });
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.RightHandWeapon;
        target.Object_Type = (int)eObjectType.Sword;
        target.Type_Damage = (int)eDamageType.Slash;
        target.Model = 1234;

        bool canApply = pattern.CanApplyToItem(target, out string failureReason);

        Assert.False(canApply);
        Assert.Equal("This item already has that appearance.", failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExtractedSkin_KeepsWeaponRulesOfTheBaseSkinPattern()
    {
        var pattern = new BlackthornPattern_ExtractedSkin(new DbItemUnique
        {
            Item_Type = (int)eInventorySlot.RightHandWeapon,
            Object_Type = (int)eObjectType.Sword,
            Type_Damage = (int)eDamageType.Crush,
            Emblem = 1234
        });
        var target = CreateEquippableItem();
        target.Item_Type = (int)eInventorySlot.RightHandWeapon;
        target.Object_Type = (int)eObjectType.Sword;
        target.Type_Damage = (int)eDamageType.Slash;

        Assert.False(pattern.CanApplyToItem(target, out string failureReason));
        Assert.Equal("This weapon skin requires a Crush weapon.", failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExtractedSkin_KeepsItsAppearanceAfterATradeStripsTheInventoryEmblem()
    {
        var template = new DbItemUnique
        {
            Emblem = 1234,
            Extension = 2,
            Object_Type = (int)eObjectType.Cloth,
            Item_Type = (int)eInventorySlot.TorsoArmor
        };
        var pattern = new BlackthornPattern_ExtractedSkin(template);

        Assert.Equal(1234, pattern.CapturedModel);
        Assert.Equal(2, pattern.CapturedExtension);

        // PlayerTradeWindow zeroes a traded item's Emblem when the guilds differ, and dyeing does
        // the same. The inventory copy goes, the pattern's own template does not.
        pattern.Emblem = 0;
        pattern.Extension = 0;

        Assert.Equal(1234, pattern.CapturedModel);
        Assert.Equal(2, pattern.CapturedExtension);

        var target = CreateEquippableItem();
        target.Object_Type = (int)eObjectType.Cloth;
        target.Item_Type = (int)eInventorySlot.TorsoArmor;
        target.Model = 50;

        Assert.True(pattern.CanApplyToItem(target, out _));
    }

    private static BlackthornPattern_ExtractedSkin CreateRobeEssence(string allowedClasses)
    {
        return new BlackthornPattern_ExtractedSkin(new DbItemUnique
        {
            Emblem = 1234,
            Object_Type = (int)eObjectType.Cloth,
            Item_Type = (int)eInventorySlot.TorsoArmor,
            AllowedClasses = allowedClasses
        });
    }

    private static DbInventoryItem CreateRobe(string allowedClasses)
    {
        var robe = CreateEquippableItem();
        robe.Object_Type = (int)eObjectType.Cloth;
        robe.Item_Type = (int)eInventorySlot.TorsoArmor;
        robe.Model = 50;
        robe.AllowedClasses = allowedClasses;
        return robe;
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExtractedSkin_StampsItsClassListOntoAnUnrestrictedItem()
    {
        var pattern = CreateRobeEssence("7");

        Assert.Equal("7", pattern.GetResultingAllowedClasses(CreateRobe("")));
        Assert.Equal("7", pattern.GetResultingAllowedClasses(CreateRobe("0")));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExtractedSkin_KeepsOnlyTheClassesItAndTheItemShare()
    {
        var pattern = CreateRobeEssence("7;8");
        var robe = CreateRobe("8;9");

        Assert.Equal("8", pattern.GetResultingAllowedClasses(robe));
        Assert.True(pattern.CanApplyToItem(robe, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExtractedSkin_RefusesAnItemNoSharedClassCouldWear()
    {
        var pattern = CreateRobeEssence("7");
        var robe = CreateRobe("9");

        Assert.False(pattern.CanApplyToItem(robe, out string failureReason));
        Assert.Contains("restricted to classes that cannot use", failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExtractedSkin_WithoutAClassListLeavesTheItemsAlone()
    {
        Assert.Null(CreateRobeEssence("").GetResultingAllowedClasses(CreateRobe("9")));
        Assert.Null(CreateRobeEssence("0").GetResultingAllowedClasses(CreateRobe("9")));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExtractedSkin_ReportsTheRestrictionItWouldAddButNotOneAlreadyThere()
    {
        var wizardOnly = CreateRobeEssence(((int)eCharacterClass.Wizard).ToString());

        // An unrestricted robe becomes Wizard only: that is worth a confirmation.
        Assert.Equal(new[] { "Wizard" }, wizardOnly.GetAddedClassRestriction(CreateRobe("")));

        // A robe that is already Wizard only ends up exactly as it was: nothing to confirm.
        Assert.Null(wizardOnly.GetAddedClassRestriction(CreateRobe(((int)eCharacterClass.Wizard).ToString())));

        // A Wizard/Sorcerer robe narrows to Wizard: the player is told what remains.
        var wizardAndSorcerer = string.Join(";", (int)eCharacterClass.Wizard, (int)eCharacterClass.Sorcerer);
        Assert.Equal(new[] { "Wizard" }, wizardOnly.GetAddedClassRestriction(CreateRobe(wizardAndSorcerer)));

        // An unrestricted pattern never restricts anything.
        Assert.Null(CreateRobeEssence("").GetAddedClassRestriction(CreateRobe("")));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void OriginalAppearance_IsRecordedOnceAndCarriedThroughEveryRebuild()
    {
        var original = CreateRobe("");
        original.Model = 50;
        original.Extension = 1;
        original.Effect = 0;

        // First skin: the look going in is what gets remembered.
        var skinned = CreateRobe("7");
        skinned.Model = 1234;
        skinned.Extension = 2;
        ItemAppearanceService.RecordOriginalAppearance(original, skinned);

        ItemOriginalAppearance record = ItemAppearanceService.GetOriginalAppearance(skinned);
        Assert.NotNull(record);
        Assert.Equal(50, record.Model);
        Assert.Equal(1, record.Extension);
        Assert.Equal(string.Empty, record.AllowedClasses);

        // A glow on top: progression is copied, and the record is neither lost nor overwritten
        // with the skinned look.
        var glowing = CreateRobe("7");
        glowing.Model = 1234;
        glowing.Effect = 12;
        BlackthornPatternItemCopyHelper.CopyProgressionData(skinned, glowing);
        ItemAppearanceService.RecordOriginalAppearance(skinned, glowing);

        record = ItemAppearanceService.GetOriginalAppearance(glowing);
        Assert.Equal(50, record.Model);
        Assert.Equal(0, record.Effect);
        Assert.Equal(string.Empty, record.AllowedClasses);

        // An item whose look never changed has nothing to go back to.
        Assert.Null(ItemAppearanceService.GetOriginalAppearance(CreateRobe("")));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PrimingPointsScaleWithEachExtractionAlreadyTaken()
    {
        var item = CreateEquippableItem();
        item.Level = 50;
        item.ItemData = new DbItemData { ItemLevelPreEnhancement = 50 };

        Assert.Equal(
            ItemExtractionService.PrimingBasePoints,
            ItemExtractionService.GetPrimingPointsNeeded(item));

        item.ItemData.ExtractionCount = 2;

        Assert.Equal(
            ItemExtractionService.PrimingBasePoints * 3,
            ItemExtractionService.GetPrimingPointsNeeded(item));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PrimingCostsTheSameWhateverTheItemLevel()
    {
        foreach (int level in new[] { 1, 12, 25, 40, 51 })
        {
            var item = CreateEquippableItem();
            item.Level = level;
            item.ItemData = new DbItemData { ItemLevelPreEnhancement = level };

            Assert.Equal(
                ItemExtractionService.PrimingBasePoints,
                ItemExtractionService.GetPrimingPointsNeeded(item));
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    // A cloak and a ring are both Magical items, so only the slot says which of them a tailor made.
    public void ACloakIsTailoredWhileJewelleryHasNoGoverningCraft()
    {
        var cloak = CreateEquippableItem();
        cloak.Object_Type = (int)eObjectType.Magical;
        cloak.Item_Type = (int)eInventorySlot.Cloak;

        Assert.Equal(eCraftingSkill.Tailoring, ItemExtractionService.GetGoverningCraft(cloak));
        Assert.True(ItemExtractionService.IsExtractableItem(cloak));

        var ring = CreateEquippableItem();
        ring.Object_Type = (int)eObjectType.Magical;
        ring.Item_Type = (int)eInventorySlot.LeftRing;

        Assert.Equal(eCraftingSkill.NoCrafting, ItemExtractionService.GetGoverningCraft(ring));
        Assert.False(ItemExtractionService.IsExtractableItem(ring));

        var sword = CreateEquippableItem();

        Assert.Equal(eCraftingSkill.WeaponCrafting, ItemExtractionService.GetGoverningCraft(sword));
        Assert.True(ItemExtractionService.IsExtractableItem(sword));
    }

    private static DbInventoryItem CreateEquippableItem()
    {
        return new DbInventoryItem
        {
            Item_Type = (int)eInventorySlot.RightHandWeapon,
            Object_Type = (int)eObjectType.Sword,
            Id_nb = "test_item",
            Name = "Test Item",
            DropsInGame = true
        };
    }

    private static eInventorySlot InvokeGetVisualPreviewSlot(DbInventoryItem target)
    {
        Type helperType = typeof(PatternPreviewRoute).Assembly.GetType("DOL.GS.PatternInventoryHelper")
            ?? throw new MissingMemberException("DOL.GS.PatternInventoryHelper");
        MethodInfo method = helperType.GetMethod(
            "GetVisualPreviewSlot",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMethodException("PatternInventoryHelper", "GetVisualPreviewSlot");

        object result = method.Invoke(null, new object[] { target })
            ?? throw new InvalidOperationException("Visual preview slot helper returned null.");
        return Assert.IsType<eInventorySlot>(result);
    }

    private static DbSkinVendorItem CreateSkinVendorItem(int objectType)
    {
        return new DbSkinVendorItem(
            "Test Skin",
            123,
            (int)eInventorySlot.RightHandWeapon,
            0,
            0,
            0,
            0,
            0,
            0,
            (int)eRealm.None,
            (int)eCharacterClass.Unknown,
            objectType,
            (int)eDamageType.Slash,
            1);
    }

    private static bool InvokeSkinOptionMatchesTarget(DbSkinVendorItem option, DbInventoryItem target)
    {
        MethodInfo method = typeof(PatternPreviewRoute).GetMethod(
            "SkinOptionMatchesTarget",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMethodException(nameof(PatternPreviewRoute), "SkinOptionMatchesTarget");

        object result = method.Invoke(null, new object[] { option, target })
            ?? throw new InvalidOperationException("Skin option match helper returned null.");
        return Assert.IsType<bool>(result);
    }

    private static Spell CreateSpell(int spellId, string name, eSpellType spellType, double value, int durationSeconds, eSpellTarget target = eSpellTarget.SELF, double damage = 0, int radius = 0)
    {
        return new Spell(new DbSpell
        {
            SpellID = spellId,
            Name = name,
            Target = target.ToString(),
            Type = spellType.ToString(),
            Damage = damage,
            Value = value,
            DamageType = (int)eDamageType.Natural,
            Duration = durationSeconds,
            Radius = radius
        }, requiredLevel: 1);
    }

    private static void WithIndexedSpells(IReadOnlyCollection<Spell> spells, Action action)
    {
        FieldInfo field = typeof(SkillBase).GetField("m_spellIndex", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingFieldException(nameof(SkillBase), "m_spellIndex");
        var index = (Dictionary<int, Spell>)(field.GetValue(null)
            ?? throw new InvalidOperationException("SkillBase spell index was not initialized."));

        var previousValues = new Dictionary<int, Spell>();
        foreach (Spell spell in spells)
        {
            if (index.TryGetValue(spell.ID, out Spell? existing) && existing != null)
                previousValues[spell.ID] = existing;
        }

        try
        {
            foreach (Spell spell in spells)
                index[spell.ID] = spell;

            action();
        }
        finally
        {
            foreach (Spell spell in spells)
            {
                if (previousValues.TryGetValue(spell.ID, out Spell? previous) && previous != null)
                    index[spell.ID] = previous;
                else
                    index.Remove(spell.ID);
            }
        }
    }
}
