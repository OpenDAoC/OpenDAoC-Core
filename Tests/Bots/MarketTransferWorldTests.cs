using System;
using System.IO;
using DOL.Database;
using DOL.Database.Handlers;
using DOL.GS;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    sealed class TransferFixture : IDisposable
    {
        readonly string _path = Path.Combine(Path.GetTempPath(), "market-transfer-" + Guid.NewGuid().ToString("N") + ".db");
        public readonly SqliteObjectDatabase Database;
        public readonly DbInventoryItem Item;
        public readonly string OriginalOwner = "fixture-seller-forsale";
        public readonly int OriginalSlot = (int)eInventorySlot.Consignment_First;

        public TransferFixture()
        {
            EnsureWorld();
            // The shared fast simulation uses Journal Mode=Off. These failure cases
            // require an actual rollback journal and an independent database file.
            Database = new SqliteObjectDatabase($"Data Source={_path};Version=3;Pooling=False;Journal Mode=Memory;Synchronous=Off;Foreign Keys=True");
            Database.RegisterDataObject(typeof(DbItemTemplate));
            Database.RegisterDataObject(typeof(DbItemUnique));
            Database.RegisterDataObject(typeof(DbItemData));
            Database.RegisterDataObject(typeof(DbInventoryItem));
            Database.RegisterDataObject(typeof(DBMail));
            var template = new DbItemTemplate { Id_nb = "transfer-ring", Name = "Transfer ring", Object_Type = (int)eObjectType.Magical,
                Item_Type = (int)eInventorySlot.LeftRing, IsTradable = true, MaxCount = 1, Model = 1 };
            Assert.True(Database.AddObject(template));
            var stored = new DbInventoryItem(template) { OwnerID = OriginalOwner, SlotPosition = OriginalSlot, SellPrice = 100, ListedRealm = 1 };
            Assert.True(Database.AddObject(stored));
            Item = Database.FindObjectByKey<DbInventoryItem>(stored.ObjectId);
            Assert.NotNull(Item);
        }

        public void ChangeOwner()
        {
            Item.OwnerID = "fixture-buyer-mail";
            Item.SlotPosition = 0;
            Item.Dirty = true;
        }

        public void AssertOriginal()
        {
            var stored = Database.FindObjectByKey<DbInventoryItem>(Item.ObjectId);
            Assert.Equal(OriginalOwner, stored.OwnerID);
            Assert.Equal(OriginalSlot, stored.SlotPosition);
            Assert.Equal(100, stored.SellPrice);
        }

        public void Dispose() => File.Delete(_path);
    }

    [Fact]
    public void MarketTransferPersistsOwnerAndBothMailRowsTogether()
    {
        using var f = new TransferFixture(); var first = PairMail("Purchase"); var second = PairMail("Proceeds");
        f.ChangeOwner(); first.ItemID = f.Item.ObjectId;
        Assert.True(f.Database.SaveRowAndAddObjectsAtomically(f.Item, first, second));
        var stored = f.Database.FindObjectByKey<DbInventoryItem>(f.Item.ObjectId);
        Assert.Equal("fixture-buyer-mail", stored.OwnerID); Assert.Equal(0, stored.SlotPosition);
        Assert.Equal(100, stored.SellPrice); Assert.Equal("Transfer ring", stored.Template.Name);
        Assert.False(f.Item.Dirty); Assert.True(first.IsPersisted); Assert.True(second.IsPersisted);
        Assert.Equal(f.Item.ObjectId, f.Database.FindObjectByKey<DBMail>(first.ObjectId).ItemID);
        Assert.Equal(second.Money, f.Database.FindObjectByKey<DBMail>(second.ObjectId).Money);
    }

    [Fact]
    public void MarketTransferSecondMailConflictRollsBackOwnershipAndFirstMail()
    {
        using var f = new TransferFixture(); var existing = PairMail("Retained");
        Assert.True(f.Database.AddObject(existing));
        var first = PairMail("Purchase"); var conflict = PairMail("Conflict"); conflict.ObjectId = existing.ObjectId;
        f.ChangeOwner();
        Assert.False(f.Database.SaveRowAndAddObjectsAtomically(f.Item, first, conflict));
        f.AssertOriginal();
        Assert.Null(f.Database.FindObjectByKey<DBMail>(first.ObjectId));
        Assert.Equal(existing.OwnerID, f.Database.FindObjectByKey<DBMail>(existing.ObjectId).OwnerID);
        Assert.Equal("Retained", f.Database.FindObjectByKey<DBMail>(existing.ObjectId).Title);
        Assert.True(f.Item.Dirty); Assert.False(first.IsPersisted); Assert.False(conflict.IsPersisted);
        conflict.ObjectId = Guid.NewGuid().ToString("N");
        Assert.True(f.Database.SaveRowAndAddObjectsAtomically(f.Item, first, conflict));
        Assert.Equal("fixture-buyer-mail", f.Database.FindObjectByKey<DbInventoryItem>(f.Item.ObjectId).OwnerID);
    }

    [Fact]
    public void MarketTransferMissingItemCannotCreateDeliveryOrProceedsMail()
    {
        using var f = new TransferFixture(); var first = PairMail("Purchase"); var second = PairMail("Proceeds");
        var removed = f.Database.FindObjectByKey<DbInventoryItem>(f.Item.ObjectId);
        Assert.True(f.Database.DeleteObject(removed));
        f.ChangeOwner();
        Assert.False(f.Database.SaveRowAndAddObjectsAtomically(f.Item, first, second));
        Assert.Null(f.Database.FindObjectByKey<DBMail>(first.ObjectId));
        Assert.Null(f.Database.FindObjectByKey<DBMail>(second.ObjectId));
        Assert.False(first.IsPersisted); Assert.False(second.IsPersisted);
    }

    [Fact]
    public void MarketTransferRejectsUnchangedMissingAndProtectedRows()
    {
        using var f = new TransferFixture(); var first = PairMail("Purchase"); var second = PairMail("Proceeds");
        Assert.False(f.Database.SaveRowAndAddObjectsAtomically(f.Item, first, second));
        Assert.False(f.Database.SaveRowAndAddObjectsAtomically(null, first, second));
        Assert.False(f.Database.SaveRowAndAddObjectsAtomically(new DbInventoryItem(), first, second));
        var protectedItem = f.Database.FindObjectByKey<DbInventoryItem>(f.Item.ObjectId, loadRelations: false);
        Assert.True(protectedItem.IsDatabaseWriteProtected);
        protectedItem.OwnerID = "not-saved";
        Assert.False(f.Database.SaveRowAndAddObjectsAtomically(protectedItem, first, second));
        f.AssertOriginal();
        Assert.Null(f.Database.FindObjectByKey<DBMail>(first.ObjectId));
        Assert.Null(f.Database.FindObjectByKey<DBMail>(second.ObjectId));
    }
}
