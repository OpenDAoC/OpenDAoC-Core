using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class RechargerTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void RechargeAll_AcceptsNonStackableGemRegardlessOfInventoryCount(int count)
    {
        var item = CreateGem(count);

        Assert.True(CanBeRecharged(item));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void RechargeAll_RejectsStackableItemsEvenWhenOnlyOneRemains(int count)
    {
        var item = CreateGem(count);
        item.MaxCount = 20;

        Assert.False(CanBeRecharged(item));
    }

    [Fact]
    public void RechargeAll_RejectsFullyChargedGem()
    {
        var item = CreateGem(0);
        item.Charges = item.MaxCharges;

        Assert.False(CanBeRecharged(item));
    }

    [Fact]
    public void RechargeAll_AcceptsGemWithOnlySecondaryChargesMissing()
    {
        var item = CreateGem(0);
        item.Charges = item.MaxCharges;
        item.SpellID1 = 1925;
        item.MaxCharges1 = 10;
        item.Charges1 = 3;

        Assert.True(CanBeRecharged(item));
    }

    [Theory]
    [InlineData((int)eObjectType.Poison, 24)]
    [InlineData((int)eObjectType.Magical, 40)]
    [InlineData((int)eObjectType.Magical, 41)]
    public void RechargeAll_StillRejectsExcludedItemTypes(int objectType, int itemType)
    {
        var item = CreateGem(0);
        item.Object_Type = objectType;
        item.Item_Type = itemType;

        Assert.False(CanBeRecharged(item));
    }

    private static DbInventoryItem CreateGem(int count) => new(new DbItemTemplate
    {
        Id_nb = "dbe_885702",
        Name = "Gem of the Undergrowth",
        PackSize = 0,
        MaxCount = 0,
        Object_Type = (int)eObjectType.Magical,
        Item_Type = 24,
        SpellID = 1925,
        MaxCharges = 10
    })
    {
        Count = count,
        Charges = 3
    };

    private static bool CanBeRecharged(DbInventoryItem item)
    {
        var recharger = (Recharger)RuntimeHelpers.GetUninitializedObject(typeof(Recharger));
        var method = typeof(Recharger).GetMethod("CanBeRecharged", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (bool)method.Invoke(recharger, [item])!;
    }
}
