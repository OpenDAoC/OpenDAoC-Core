using DOL.Database;
using DOL.GS;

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
        Assert.Equal("This speed pattern is for a weapon used in another slot.", failureReason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RechargePattern_RejectsFullyChargedItems()
    {
        var pattern = new BlackthornRecharge();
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
    [InlineData(eSpellType.DirectDamage, false, 101)]
    [InlineData(eSpellType.DirectDamage, true, 91)]
    [InlineData(eSpellType.Lifedrain, false, 71)]
    [InlineData(eSpellType.DamageAdd, false, 11.9)]
    public void PatternHelper_ReturnsExpectedDamageCaps(eSpellType spellType, bool aoe, double expected)
    {
        double result = BlackthornPatternHelper.GetMaxDamageForSpellType(spellType, aoe);

        Assert.Equal(expected, result);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(eSpellType.Lifedrain, 100)]
    [InlineData(eSpellType.Heal, 91)]
    [InlineData(eSpellType.PowerHeal, 95)]
    [InlineData(eSpellType.CombatSpeedBuff, 23)]
    public void PatternHelper_ReturnsExpectedValueCaps(eSpellType spellType, double expected)
    {
        double result = BlackthornPatternHelper.GetMaxValueForSpellType(spellType);

        Assert.Equal(expected, result);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(eSpellType.DirectDamage, false, false, 96, 101)]
    [InlineData(eSpellType.DirectDamage, false, true, 96, 101)]
    [InlineData(eSpellType.DirectDamage, true, false, 86, 91)]
    [InlineData(eSpellType.AblativeArmor, false, true, 101, 115)]
    [InlineData(eSpellType.CombatSpeedBuff, false, false, 21, 23)]
    public void PatternHelper_GeneratedUpgradeStaysWithinDeclaredRange(eSpellType spellType, bool aoe, bool isRare, double min, double max)
    {
        for (int i = 0; i < 25; i++)
        {
            double result = BlackthornPatternHelper.GenerateUpgradeForSpellType(spellType, isRare, aoe);

            Assert.InRange(result, min, max);
        }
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
}
