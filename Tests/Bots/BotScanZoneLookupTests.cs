using System;
using System.Collections.Generic;
using DOL.GS;
using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

public sealed class BotScanZoneLookupTests
{
    static Zone Zone(int x, int y, int width = 65536, int height = 65536) =>
        new(null, 1, "lookup test", x, y, width, height, 0, false, 0, false, 0, 0, 0, 0, 0, true);

    static Zone Linear(IReadOnlyList<Zone> zones, int x, int y)
    {
        foreach (Zone zone in zones)
            if (zone.IsPointInZone(x, y)) return zone;
        return null;
    }

    [Fact]
    public void SmallAndEmptyInputsKeepHalfOpenBounds()
    {
        Assert.Null(new BotScanZoneLookup(Array.Empty<Zone>()).Find(0, 0));
        Zone zone = Zone(-10, -20, 30, 40);
        var lookup = new BotScanZoneLookup(new[] { zone });
        Assert.Same(zone, lookup.Find(-10, -20));
        Assert.Same(zone, lookup.Find(19, 19));
        Assert.Null(lookup.Find(20, 19));
        Assert.Null(lookup.Find(19, 20));
        Assert.Null(lookup.Find(-11, -20));
        Assert.Equal(0, lookup.CachedCellCount);
    }

    [Fact]
    public void IndexedLookupMatchesNativeOrderAcrossBoundariesAndOverlaps()
    {
        Zone[] zones = { Zone(-65540, -65540, 20, 20), Zone(-65536, -65536), Zone(0, 0),
            Zone(0, 0, 100000, 100000), Zone(131072, 0) };
        var lookup = new BotScanZoneLookup(zones);
        int[] coordinates = { int.MinValue, -65541, -65540, -65537, -65536, -65521, -65520, -1, 0, 1,
            65535, 65536, 99999, 100000, 131071, 131072, 196607, 196608, int.MaxValue };
        foreach (int x in coordinates)
            foreach (int y in coordinates) Assert.Same(Linear(zones, x, y), lookup.Find(x, y));
        Assert.Same(zones[0], lookup.Find(-65536, -65536));
        Assert.Same(zones[2], lookup.Find(0, 0));
    }

    [Fact]
    public void RandomPointsMatchNativeWithIrregularAndOverflowBounds()
    {
        Zone[] zones = { Zone(-80000, -90000, 110000, 150000), Zone(100, -100, 170000, 75000),
            Zone(500000, 500000, 0, 1), Zone(int.MinValue, 0, -1, 65536),
            Zone(int.MaxValue - 10, -1000, 100, 100000), Zone(0, int.MinValue, 65536, -1) };
        var lookup = new BotScanZoneLookup(zones);
        var random = new Random(948);
        for (int i = 0; i < 15000; i++)
        {
            int x = (int)random.NextInt64(int.MinValue, (long)int.MaxValue + 1);
            int y = (int)random.NextInt64(int.MinValue, (long)int.MaxValue + 1);
            Assert.Same(Linear(zones, x, y), lookup.Find(x, y));
        }
        foreach (int x in new[] { int.MinValue, int.MinValue + 1, -1, 0, int.MaxValue - 1, int.MaxValue })
            foreach (int y in new[] { int.MinValue, -1, 0, 65535, int.MaxValue })
                Assert.Same(Linear(zones, x, y), lookup.Find(x, y));
        Assert.Equal(BotScanZoneLookup.MaximumCachedCells, lookup.CachedCellCount);
    }

    [Fact]
    public void CacheLimitFallsBackWithoutChangingResults()
    {
        Zone hit = Zone(0, 0);
        Zone[] zones = { hit, hit, hit, hit, hit };
        var lookup = new BotScanZoneLookup(zones);
        for (int i = 0; i < 1000; i++) Assert.Null(lookup.Find((i + 1) * 65536, 0));
        Assert.Same(hit, lookup.Find(0, 0));
        Assert.Equal(BotScanZoneLookup.MaximumCachedCells, lookup.CachedCellCount);
    }

    [Fact]
    public void EachScanTakesItsOwnZoneOrderSnapshot()
    {
        Zone first = Zone(0, 0), second = Zone(0, 0);
        var zones = new List<Zone> { first, second, first, second, first };
        var old = new BotScanZoneLookup(zones);
        zones.RemoveAt(0);
        zones.Add(second);
        Assert.Same(first, old.Find(0, 0));
        Assert.Same(second, new BotScanZoneLookup(zones).Find(0, 0));
    }

    [Fact]
    public void NullEntryStillThrowsOnlyWhenReachedInZoneOrder()
    {
        Zone hit = Zone(0, 0);
        var lookup = new BotScanZoneLookup(new[] { hit, null, hit, hit, hit });
        Assert.Same(hit, lookup.Find(0, 0));
        Assert.Throws<NullReferenceException>(() => lookup.Find(-1, -1));
    }
}
