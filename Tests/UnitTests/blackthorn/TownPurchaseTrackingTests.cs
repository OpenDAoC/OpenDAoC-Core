using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public class TownPurchaseTrackingTests
{
    private sealed class Inventory : GameLivingInventory
    {
        protected override eInventorySlot GetValidInventorySlot(eInventorySlot slot) =>
            slot >= eInventorySlot.FirstBackpack && slot <= eInventorySlot.LastBackpack
                ? slot : eInventorySlot.Invalid;
    }

    private static GameInventoryItem Source(int maxCount = 10) =>
        GameInventoryItem.Create(new DbItemTemplate { Id_nb = "town-purchase-test", Name = "Test", MaxCount = maxCount, PackSize = 1 });

    [Fact]
    public void NewStacksOwnMetadataAndTemporarySourceDoesNot()
    {
        var inventory = new Inventory();
        var source = Source();

        Assert.True(TownPurchaseTracking.AddToBackpack(inventory, source, 15, "Camelot"));

        Assert.Null(source.ItemData);
        var first = inventory.GetItem(eInventorySlot.FirstBackpack);
        var second = inventory.GetItem(eInventorySlot.FirstBackpack + 1);
        Assert.Equal(10, first.Count);
        Assert.Equal(5, second.Count);
        foreach (var item in new[] { first, second })
        {
            Assert.NotEqual(source.ObjectId, item.ObjectId);
            Assert.Equal(item.ObjectId, item.ItemData.ObjectId);
            Assert.Equal("Camelot", item.ItemData.BoughtInTown);
            Assert.False(item.ItemData.IsPersisted);
        }
        Assert.NotSame(first.ItemData, second.ItemData);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void ExistingStackKeepsEnhancementMetadataAndUntouchedStacksStayUnchanged(int purchasedCount)
    {
        var inventory = new Inventory();
        var full = Source();
        full.Count = 10;
        var partial = Source();
        partial.Count = 8;
        var data = new DbItemData { ObjectId = partial.ObjectId, EnhancedBy = "Crafter", QualityAssessmentXP = 42 };
        partial.ItemData = data;
        inventory.AddItem(eInventorySlot.FirstBackpack, full);
        inventory.AddItem(eInventorySlot.FirstBackpack + 1, partial);

        Assert.True(TownPurchaseTracking.AddToBackpack(inventory, Source(), purchasedCount, "Camelot"));

        Assert.Null(full.ItemData);
        Assert.Equal(10, partial.Count);
        Assert.Same(data, partial.ItemData);
        Assert.Equal("Crafter", data.EnhancedBy);
        Assert.Equal(42, data.QualityAssessmentXP);
        Assert.Equal("Camelot", data.BoughtInTown);
        if (purchasedCount > 2)
        {
            var overflow = inventory.GetItem(eInventorySlot.FirstBackpack + 2);
            Assert.Equal(purchasedCount - 2, overflow.Count);
            Assert.Equal(overflow.ObjectId, overflow.ItemData.ObjectId);
            Assert.Equal("Camelot", overflow.ItemData.BoughtInTown);
        }
    }

    [Fact]
    public void FailedPurchaseCreatesNoMetadata()
    {
        var inventory = new Inventory();
        var source = Source(1);
        Assert.False(TownPurchaseTracking.AddToBackpack(inventory, source, 1000, "Camelot"));
        Assert.Null(source.ItemData);
        Assert.Null(inventory.GetItem(eInventorySlot.FirstBackpack));
    }

    [Fact]
    public void PurchaseOutsideTownCreatesNoMetadata()
    {
        var inventory = new Inventory();
        Assert.True(TownPurchaseTracking.AddToBackpack(inventory, Source(), 1, ""));
        Assert.Null(inventory.GetItem(eInventorySlot.FirstBackpack).ItemData);
    }
}
