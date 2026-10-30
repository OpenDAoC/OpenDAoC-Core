using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using DOL.GS;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    sealed class SpatialObject : GameObject
    {
        readonly eGameObjectType _type;
        public SpatialObject(eGameObjectType type) => _type = type;
        public override eGameObjectType GameObjectType => _type;
    }
    static SubZone[] StorageCells(Zone zone) => (SubZone[])typeof(Zone).GetField("_subZones", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(zone)!;
    static Zone StorageZone() => new(null, 1, "spatial test", 0, 0, 65536, 65536, 0, false, 0, false, 0, 0, 0, 0, 0, true);
    static SubZone StorageCellAt(Zone zone, int x, int y)
    {
        int index = (short)typeof(Zone).GetMethod("GetSubZoneIndex", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(zone, new object[] { x, y })!;
        return StorageCells(zone)[index];
    }

    [Fact]
    public void SpatialEmptyQueriesDoNotCreateCollectionsAndPublicIndexerIsStable()
    {
        EnsureWorld();
        Zone zone = StorageZone(); var found = new List<GameObject>();
        foreach (eGameObjectType type in Enum.GetValues<eGameObjectType>())
        {
            zone.GetObjectsInRadius(30000, 30000, 0, type, 10000, found);
            Assert.Empty(found);
            foreach (SubZone cell in StorageCells(zone)) Assert.Null(cell.GetObjectsIfAllocated(type));
        }
        Assert.Empty(zone.GetPlayersOfZone());
        Assert.Empty(zone.GetNPCsOfZone(new[] { eRealm.None }, 0, 255, 0, 0, false));
        SubZone first = StorageCells(zone)[0];
        foreach (eGameObjectType type in Enum.GetValues<eGameObjectType>()) Assert.Null(first.GetObjectsIfAllocated(type));
        var list = first[eGameObjectType.NPC];
        Assert.Same(list, first[eGameObjectType.NPC]); Assert.Same(list, first.GetObjectsIfAllocated(eGameObjectType.NPC));
        Assert.Equal(0, list.Count); Assert.Null(first.GetObjectsIfAllocated(eGameObjectType.PLAYER));
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public void SpatialAddMoveRemovePreserveOwnershipOrderAndGuardChecks(int category)
    {
        EnsureWorld();
        var type = (eGameObjectType)category; var from = new SubZone(null); var to = new SubZone(null);
        var a = new SpatialObject(type); var b = new SpatialObject(type);
        from.AddObject(a.SubZoneObject.Node); from.AddObject(b.SubZoneObject.Node);
        var original = from[type];
        Assert.Equal(new GameObject[] { a, b }, original.Select(n => n.Value));
        Assert.Throws<ArgumentException>(() => from.AddObject(a.SubZoneObject.Node));
        Assert.Throws<ArgumentException>(() => to.RemoveObject(a.SubZoneObject.Node));
        to.AddObjectToThisAndRemoveFromOther(a.SubZoneObject.Node, from);
        Assert.Same(to, a.SubZoneObject.CurrentSubZone); Assert.Same(from, b.SubZoneObject.CurrentSubZone);
        Assert.Single(from[type]); Assert.Single(to[type]); Assert.Same(original, from[type]);
        Assert.Throws<ArgumentException>(() => to.AddObjectToThisAndRemoveFromOther(a.SubZoneObject.Node, to));
        to.RemoveObject(a.SubZoneObject.Node); from.RemoveObject(b.SubZoneObject.Node);
        Assert.Null(a.SubZoneObject.CurrentSubZone); Assert.Null(b.SubZoneObject.CurrentSubZone);
        Assert.Equal(0, from[type].Count); Assert.Equal(0, to[type].Count);
        Assert.Same(original, from[type]);
    }

    [Fact]
    public async Task SpatialConcurrentFirstAddsPublishOneCollectionWithoutLosingNodes()
    {
        EnsureWorld();
        var cell = new SubZone(null); var objects = Enumerable.Range(0, 128).Select(_ => new SpatialObject(eGameObjectType.NPC)).ToArray();
        var lists = new WriteLockedLinkedList<GameObject>[objects.Length];
        await Task.WhenAll(objects.Select((obj, index) => Task.Run(() =>
        {
            cell.AddObject(obj.SubZoneObject.Node); lists[index] = cell[eGameObjectType.NPC];
        }))).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.All(lists, list => Assert.Same(lists[0], list)); Assert.Equal(objects.Length, lists[0].Count);
        Assert.Equal(objects.Length, lists[0].Select(n => n.Value).Distinct(ReferenceEqualityComparer.Instance).Count());
        foreach (SpatialObject obj in objects) { Assert.Same(cell, obj.SubZoneObject.CurrentSubZone); cell.RemoveObject(obj.SubZoneObject.Node); }
    }

    [Fact]
    public async Task SpatialOppositeMovesKeepOriginalLockOrderingAndMembership()
    {
        EnsureWorld();
        var a = new SubZone(null); var b = new SubZone(null);
        var objects = Enumerable.Range(0, 24).Select(_ => new SpatialObject(eGameObjectType.NPC)).ToArray();
        for (int i = 0; i < objects.Length; i++) (i % 2 == 0 ? a : b).AddObject(objects[i].SubZoneObject.Node);
        await Task.WhenAll(objects.Select((obj, index) => Task.Run(() =>
        {
            SubZone current = index % 2 == 0 ? a : b;
            for (int i = 0; i < 200; i++)
            {
                SubZone next = current == a ? b : a;
                next.AddObjectToThisAndRemoveFromOther(obj.SubZoneObject.Node, current); current = next;
            }
        }))).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(objects.Length, a[eGameObjectType.NPC].Count + b[eGameObjectType.NPC].Count);
        Assert.Equal(objects.Length, a[eGameObjectType.NPC].Concat(b[eGameObjectType.NPC]).Select(n => n.Value).Distinct(ReferenceEqualityComparer.Instance).Count());
        foreach (SpatialObject obj in objects) obj.SubZoneObject.CurrentSubZone.RemoveObject(obj.SubZoneObject.Node);
    }

    [Fact]
    public void SpatialRadiusQueriesMatchBruteForceAcrossCategoriesCellsAndExactEdges()
    {
        EnsureWorld();
        Zone zone = StorageZone(); var random = new Random(948); var objects = new List<SpatialObject>();
        for (int i = 0; i < 500; i++)
        {
            var obj = new SpatialObject((eGameObjectType)(i % 5)) { X = random.Next(65536), Y = random.Next(65536), Z = 0 };
            objects.Add(obj); StorageCellAt(zone, obj.X, obj.Y).AddObject(obj.SubZoneObject.Node);
        }
        // Exact radius inclusion/exclusion in the same cell, without changing spatial rounding.
        foreach (int x in new[] { 999, 1000, 1001 })
        {
            var obj = new SpatialObject(eGameObjectType.NPC) { X = x, Y = 0 };
            objects.Add(obj); StorageCellAt(zone, obj.X, obj.Y).AddObject(obj.SubZoneObject.Node);
        }
        for (int query = 0; query < 100; query++)
        {
            int x = query == 0 ? 0 : random.Next(65536), y = query == 0 ? 0 : random.Next(65536);
            int radius = query == 0 ? 1000 : random.Next(1, 6000); var type = (eGameObjectType)(query == 0 ? 1 : query % 5);
            var found = new List<GameObject>(); zone.GetObjectsInRadius(x, y, 0, type, radius, found);
            var expected = objects.Where(obj => obj.GameObjectType == type && (long)(obj.X - x) * (obj.X - x) + (long)(obj.Y - y) * (obj.Y - y) <= (long)radius * radius).ToHashSet<GameObject>(ReferenceEqualityComparer.Instance);
            Assert.Equal(expected.Count, found.Count); Assert.True(expected.SetEquals(found));
        }
        foreach (SpatialObject obj in objects) obj.SubZoneObject.CurrentSubZone.RemoveObject(obj.SubZoneObject.Node);
    }
}
