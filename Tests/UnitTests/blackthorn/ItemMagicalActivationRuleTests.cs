using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class ItemMagicalActivationRuleTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EveryProcAndChargeSlotShowsOnlyTheEffectiveMinimumLevel(int slot)
    {
        var item = Equipment();
        switch (slot)
        {
            case 1: item.ProcSpellID = 123; break;
            case 2: item.ProcSpellID1 = 123; break;
            case 3: item.SpellID = 123; break;
            case 4: item.SpellID1 = 123; break;
        }

        string rule = GameInventoryItem.GetMagicalPropertiesActivationRule(item);

        // Level-50 equipment's effective gate is 36, not its stored requirement of 47.
        Assert.Equal("Magical effects require level 36.", rule);
    }

    [Theory]
    [InlineData(40, 20, 20)]
    [InlineData(41, 20, 20)]
    [InlineData(40, 0, 1)]
    [InlineData(41, -1, 1)]
    public void PotionsShowOnlyTheirEffectiveMinimumLevel(int itemType, int requirement, int expected)
    {
        var item = new GameInventoryItem(new DbItemTemplate
        {
            Object_Type = (int)eObjectType.Magical,
            Item_Type = itemType,
            LevelRequirement = requirement,
            SpellID = 123
        });

        string rule = GameInventoryItem.GetMagicalPropertiesActivationRule(item);

        Assert.Equal($"Magical effects require level {expected}.", rule);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(6, 1)]
    [InlineData(7, 2)]
    [InlineData(10, 5)]
    [InlineData(45, 35)]
    [InlineData(46, 36)]
    [InlineData(50, 36)]
    [InlineData(60, 36)]
    public void EquipmentMinimumFollowsTheConGridAndLevel36Exception(int itemLevel, int expected)
    {
        var item = Equipment();
        item.Level = itemLevel;
        item.ProcSpellID = 123;

        Assert.Equal($"Magical effects require level {expected}.",
            GameInventoryItem.GetMagicalPropertiesActivationRule(item));
    }

    [Fact]
    public void OrdinaryItemsAndAppliedPoisonsDoNotGetProcChargeRules()
    {
        var item = Equipment();
        Assert.Null(GameInventoryItem.GetMagicalPropertiesActivationRule(item));
        item.PoisonSpellID = 123;
        Assert.Null(GameInventoryItem.GetMagicalPropertiesActivationRule(item));
        Assert.Null(GameInventoryItem.GetMagicalPropertiesActivationRule(null!));
    }

    private static GameInventoryItem Equipment() => new(new DbItemTemplate
    {
        Object_Type = (int)eObjectType.Sword,
        Item_Type = (int)eInventorySlot.RightHandWeapon,
        Level = 50,
        LevelRequirement = 47
    });
}
