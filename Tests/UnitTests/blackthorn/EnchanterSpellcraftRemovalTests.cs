using System.Reflection;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class EnchanterSpellcraftRemovalTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void CalculRemoveSpellcraftPrice_ChargesFlatThreeHundredGold()
    {
        long price = Enchanter.CalculRemoveSpellcraftPrice();

        Assert.Equal(Money.GetMoney(0, 0, 300, 0, 0), price);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HasSpellcraftedBonuses_RequiresCraftedItemWithOneOfFirstFourBonusSlots()
    {
        var craftedImbued = CreateCraftedItem();
        craftedImbued.Bonus3Type = (int)eProperty.Dexterity;
        craftedImbued.Bonus3 = 19;

        var craftedClean = CreateCraftedItem();

        var droppedImbued = CreateCraftedItem();
        droppedImbued.IsCrafted = false;
        droppedImbued.Bonus1Type = (int)eProperty.Strength;
        droppedImbued.Bonus1 = 22;

        Assert.True(HasSpellcraftedBonuses(craftedImbued));
        Assert.False(HasSpellcraftedBonuses(craftedClean));
        Assert.False(HasSpellcraftedBonuses(droppedImbued));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ClearSpellcraftedBonuses_ClearsOnlyNormalCraftedSpellcraftSlots()
    {
        var item = CreateCraftedItem();
        item.Bonus1Type = (int)eProperty.Strength;
        item.Bonus1 = 22;
        item.Bonus2Type = (int)eProperty.Constitution;
        item.Bonus2 = 19;
        item.Bonus3Type = (int)eProperty.Resist_Heat;
        item.Bonus3 = 7;
        item.Bonus4Type = (int)eProperty.MaxHealth;
        item.Bonus4 = 40;
        item.Bonus5Type = (int)eProperty.Dexterity;
        item.Bonus5 = 12;
        item.Bonus = 35;

        ClearSpellcraftedBonuses(item);

        Assert.Equal(0, item.Bonus1Type);
        Assert.Equal(0, item.Bonus1);
        Assert.Equal(0, item.Bonus2Type);
        Assert.Equal(0, item.Bonus2);
        Assert.Equal(0, item.Bonus3Type);
        Assert.Equal(0, item.Bonus3);
        Assert.Equal(0, item.Bonus4Type);
        Assert.Equal(0, item.Bonus4);
        Assert.Equal((int)eProperty.Dexterity, item.Bonus5Type);
        Assert.Equal(12, item.Bonus5);
        Assert.Equal(35, item.Bonus);
    }

    private static DbInventoryItem CreateCraftedItem()
    {
        return new DbInventoryItem
        {
            IsCrafted = true,
            Item_Type = (int)eInventorySlot.TorsoArmor,
            Object_Type = (int)eObjectType.Scale,
            Level = 50,
            Name = "Test Imbued Hauberk"
        };
    }

    private static bool HasSpellcraftedBonuses(DbInventoryItem item)
    {
        return (bool)GetPrivateMethod(nameof(HasSpellcraftedBonuses)).Invoke(null, [item])!;
    }

    private static void ClearSpellcraftedBonuses(DbInventoryItem item)
    {
        GetPrivateMethod(nameof(ClearSpellcraftedBonuses)).Invoke(null, [item]);
    }

    private static MethodInfo GetPrivateMethod(string name)
    {
        return typeof(Enchanter).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)
               ?? throw new InvalidOperationException($"Missing Enchanter.{name} helper.");
    }
}
