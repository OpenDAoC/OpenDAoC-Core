using System;
using System.Reflection;
using DOL.Database;
using DOL.Database.Attributes;
using DOL.GS;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [DataTable(TableName = "pair_identity_guard")]
    public sealed class PairIdentity : DataObject
    {
        [PrimaryKey(AutoIncrement = true)] public int Id { get; set; }
    }

    [DataTable(TableName = "pair_cache_guard", PreCache = true)]
    public sealed class PairCached : DataObject
    {
        [DataElement(AllowDbNull = false)] public string Value { get; set; }
    }
    static SqlObjectDatabase PairDatabase()
    {
        EnsureWorld();
        GameServer.Database.RegisterDataObject(typeof(DBMail));
        return Assert.IsAssignableFrom<SqlObjectDatabase>(GameServer.Database);
    }

    static DBMail PairMail(string name) => new()
    {
        OwnerID = "pair-owner-" + Guid.NewGuid().ToString("N"), SenderID = "pair-sender",
        Title = name, Text = "Unicode Ω ' ; @p1_0", Money = 123, ItemID = null,
        SentTime = new DateTime(2026, 10, 29, 1, 2, 3, DateTimeKind.Utc), IsClaimed = false
    };

    [Fact]
    public void MarketMailPairPersistsBothIndependentRowsWithBoundValues()
    {
        var database = PairDatabase(); var buyer = PairMail("Purchase"); var seller = PairMail("Proceeds");
        buyer.Money = 0; buyer.ItemID = "item-'Ω"; seller.Money = 456;
        Assert.True(database.AddObjectsAtomically(buyer, seller));
        Assert.True(buyer.IsPersisted); Assert.True(seller.IsPersisted);
        Assert.False(buyer.Dirty); Assert.False(seller.Dirty);
        foreach (var expected in new[] { buyer, seller })
        {
            var actual = database.FindObjectByKey<DBMail>(expected.ObjectId);
            Assert.NotNull(actual); Assert.Equal(expected.OwnerID, actual.OwnerID);
            Assert.Equal(expected.SenderID, actual.SenderID); Assert.Equal(expected.Title, actual.Title);
            Assert.Equal(expected.Text, actual.Text); Assert.Equal(expected.Money, actual.Money);
            Assert.Equal(expected.ItemID, actual.ItemID); Assert.Equal(expected.SentTime, actual.SentTime.ToUniversalTime());
            Assert.False(actual.IsClaimed);
        }
        database.DeleteObject(buyer); database.DeleteObject(seller);
    }

    [Fact]
    public void MarketMailPairSecondRowConflictLeavesFirstAbsentAndExistingMailUntouched()
    {
        var database = PairDatabase(); var existing = PairMail("Existing");
        Assert.True(database.AddObject(existing));
        var first = PairMail("New first"); var conflict = PairMail("Conflicting second");
        conflict.ObjectId = existing.ObjectId;
        Assert.False(database.AddObjectsAtomically(first, conflict));
        Assert.False(first.IsPersisted); Assert.False(conflict.IsPersisted);
        Assert.Null(database.FindObjectByKey<DBMail>(first.ObjectId));
        var retained = database.FindObjectByKey<DBMail>(existing.ObjectId);
        Assert.Equal(existing.OwnerID, retained.OwnerID); Assert.Equal(existing.Title, retained.Title);
        Assert.Equal(existing.Money, retained.Money);
        database.DeleteObject(existing);
    }

    [Fact]
    public void MarketMailPairDuplicateKeysCanBeRetriedWithoutPartialRows()
    {
        var database = PairDatabase(); var first = PairMail("First"); var second = PairMail("Second");
        second.ObjectId = first.ObjectId;
        Assert.False(database.AddObjectsAtomically(first, second));
        Assert.Null(database.FindObjectByKey<DBMail>(first.ObjectId));
        second.ObjectId = Guid.NewGuid().ToString("N");
        Assert.True(database.AddObjectsAtomically(first, second));
        Assert.Equal(first.OwnerID, database.FindObjectByKey<DBMail>(first.ObjectId).OwnerID);
        Assert.Equal(second.OwnerID, database.FindObjectByKey<DBMail>(second.ObjectId).OwnerID);
        database.DeleteObject(first); database.DeleteObject(second);
    }

    [Fact]
    public void MarketMailPairRejectsInvalidOrProtectedInputsBeforeWriting()
    {
        var database = PairDatabase(); var first = PairMail("First"); var second = PairMail("Second");
        Assert.False(database.AddObjectsAtomically(null, second));
        Assert.False(database.AddObjectsAtomically(first, first));
        Assert.False(database.AddObjectsAtomically(first, new DbItemTemplate()));
        second.AllowAdd = false;
        Assert.False(database.AddObjectsAtomically(first, second));
        second.AllowAdd = true; second.IsPersisted = true;
        Assert.False(database.AddObjectsAtomically(first, second));
        second.IsPersisted = false;
        typeof(DataObject).GetMethod("ProtectFromDatabaseWrites", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(second, null);
        Assert.False(database.AddObjectsAtomically(first, second));
        Assert.Null(database.FindObjectByKey<DBMail>(first.ObjectId));
        Assert.Null(database.FindObjectByKey<DBMail>(second.ObjectId));
    }

    [Fact]
    public void MarketMailPairRejectsDatabaseGeneratedKeys()
    {
        var database = PairDatabase();
        database.RegisterDataObject(typeof(PairIdentity));
        var first = new PairIdentity(); var second = new PairIdentity();
        Assert.False(database.AddObjectsAtomically(first, second));
        Assert.False(first.IsPersisted); Assert.False(second.IsPersisted);
        Assert.Empty(database.SelectAllObjects<PairIdentity>());
    }

    [Fact]
    public void MarketMailPairPublishesBothCacheEntriesOnlyAfterSuccessfulInsert()
    {
        var database = PairDatabase(); database.RegisterDataObject(typeof(PairCached));
        var first = new PairCached { Value = "first" }; var second = new PairCached { Value = "second" };
        Assert.True(database.AddObjectsAtomically(first, second));
        Assert.True(first.IsPersisted); Assert.True(second.IsPersisted);
        Assert.Same(first, database.FindObjectByKey<PairCached>(first.ObjectId));
        Assert.Same(second, database.FindObjectByKey<PairCached>(second.ObjectId));
        var next = new PairCached { Value = "next" }; var conflict = new PairCached { ObjectId = second.ObjectId, Value = "conflict" };
        Assert.False(database.AddObjectsAtomically(next, conflict));
        Assert.Null(database.FindObjectByKey<PairCached>(next.ObjectId));
        Assert.Same(second, database.FindObjectByKey<PairCached>(second.ObjectId));
        database.DeleteObject(first); database.DeleteObject(second);
    }
}
