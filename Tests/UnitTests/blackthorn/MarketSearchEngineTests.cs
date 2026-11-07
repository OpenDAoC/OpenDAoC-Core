using System.Linq;
using DOL.Database;
using DOL.GS;

namespace DOL.UnitTests.Blackthorn;

public sealed class MarketSearchEngineTests
{
    private static DbInventoryItem Item(string owner, ushort lot) => new() { OwnerID = owner, OwnerLot = lot };

    [Fact]
    public void RealmOnlySearchReturnsEveryListingOfThatRealmAsACopy()
    {
        using MarketSearchEngine engine = new();
        DbInventoryItem albA = Item("a", 10), albB = Item("b", 20), mid = Item("c", 1500);
        foreach (DbInventoryItem item in new[] { albA, albB, mid })
            Assert.True(engine.AddItem(item));

        var found = engine.Search(new ItemQuery(Realm: eRealm.Albion)).ToList();
        Assert.Equal(2, found.Count);
        Assert.Contains(albA, found);
        Assert.Contains(albB, found);

        // The result is a snapshot: later index changes must not show up in it.
        var snapshot = engine.Search(new ItemQuery(Realm: eRealm.Albion));
        Assert.True(engine.RemoveItem(albA));
        Assert.Equal(2, snapshot.Count());
    }

    [Fact]
    public void SearchOnSeveralIndexesIntersectsThem()
    {
        using MarketSearchEngine engine = new();
        DbInventoryItem mine = Item("me", 10), other = Item("you", 10), mineMid = Item("me", 1500);
        foreach (DbInventoryItem item in new[] { mine, other, mineMid })
            engine.AddItem(item);

        Assert.Equal([mine], engine.Search(new ItemQuery(Realm: eRealm.Albion, Owner: "me")).ToList());
        Assert.Empty(engine.Search(new ItemQuery(Realm: eRealm.Hibernia, Owner: "me")));
    }
}
