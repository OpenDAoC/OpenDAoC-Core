using System.Linq;
using DOL.GS.MapFog;
using Xunit;

namespace Blackthorn.UnitTests;

public sealed class MapRegionsTests
{
    [Fact]
    public void EveryOverworldZoneHas25To30Regions()
    {
        ushort[] zones = MapRegions.ZoneIds.ToArray();
        Assert.True(zones.Length >= 40, $"only {zones.Length} zones loaded");
        Assert.Contains((ushort)100, zones);
        foreach (ushort zoneId in zones)
        {
            int count = MapRegions.Get(zoneId).Regions.Length;
            Assert.InRange(count, 25, 30);
        }
    }

    [Fact]
    public void EveryPointOfAZoneIsInARegion()
    {
        foreach (ushort zoneId in MapRegions.ZoneIds)
        {
            var regions = MapRegions.Get(zoneId);
            var ids = regions.Regions.Select(r => r.Id).ToHashSet();
            for (int y = 256; y < 65536; y += 1024)
            {
                for (int x = 256; x < 65536; x += 1024)
                {
                    Assert.Contains(MapRegions.RegionAt(zoneId, x, y), ids);
                }
            }

            // Each region shows up in the lookup (none is lost between neighbours).
            var seen = Enumerable.Range(0, MapRegions.LookupSize * MapRegions.LookupSize)
                .Select(i => MapRegions.RegionAt(zoneId, (i % MapRegions.LookupSize) * 512 + 256, (i / MapRegions.LookupSize) * 512 + 256))
                .ToHashSet();
            Assert.True(ids.SetEquals(seen), $"zone {zoneId}: lookup misses {string.Join(",", ids.Except(seen))}");
        }
    }

    [Fact]
    public void TownsAreWholeRegions()
    {
        // Mularn (Vale of Mularn) sits at 804091, 724155 in region 240; the zone starts at 92 x 82 sectors.
        int x = 804091 - 92 * 8192, y = 724155 - 82 * 8192;
        int centre = MapRegions.RegionAt(100, x, y);
        var region = MapRegions.Get(100).Regions.Single(r => r.Id == centre);
        Assert.Equal("town", region.Kind);
        Assert.Equal("Mularn", region.Name);
        for (int dx = -2500; dx <= 2500; dx += 500)
        {
            for (int dy = -2500; dy <= 2500; dy += 500)
            {
                if (dx * dx + dy * dy <= 2500 * 2500)
                {
                    Assert.Equal(centre, MapRegions.RegionAt(100, x + dx, y + dy));
                }
            }
        }
    }

    [Fact]
    public void EnteringARegionRevealsItOnce()
    {
        var fog = new PlayerMapFog("test");
        int region = fog.OnMove(100, 10000, 10000, 65536, 65536);
        Assert.NotEqual(0, region);
        Assert.Equal(region, MapRegions.RegionAt(100, 10000, 10000));
        Assert.Equal(0, fog.OnMove(100, 10100, 10000, 65536, 65536));
        Assert.Equal(MapRegions.Bit(region), fog.GetRevealed(100));

        var dirty = fog.TakeDirty();
        Assert.Single(dirty);
        Assert.Null(fog.TakeDirty());

        fog.ClearZone(100);
        Assert.Equal(0UL, fog.GetRevealed(100));
        Assert.Equal(region, fog.OnMove(100, 10000, 10000, 65536, 65536));
    }

    [Fact]
    public void LoadedRowsMergeWithEarlierReveals()
    {
        var fog = new PlayerMapFog("test");
        Assert.True(fog.Reveal(100, 3));
        fog.TakeDirty();
        fog.Load(new[] { new DOL.Database.DBCharacterMapRegions { ZoneID = 100, Revealed = 1 } });
        Assert.Equal(MapRegions.Bit(1) | MapRegions.Bit(3), fog.GetRevealed(100));
        Assert.NotNull(fog.TakeDirty());
    }

    [Fact]
    public void OnlyAResetReplacesTheStoredMask()
    {
        var fog = new PlayerMapFog("test");
        Assert.True(fog.Reveal(100, 2));
        Assert.False(fog.TakeDirty().Single().Replace); // merged into the row, so a failed load loses nothing

        fog.ClearZone(100);
        Assert.True(fog.TakeDirty().Single().Replace);
        Assert.True(fog.Reveal(100, 4));
        Assert.False(fog.TakeDirty().Single().Replace);
    }

    [Fact]
    public void DungeonsAndCitiesHaveNoRegions()
    {
        Assert.Null(MapRegions.Get(26)); // City of Camelot
        Assert.Null(MapRegions.Get(129)); // Nisse's Lair
        Assert.Equal(0, MapRegions.RegionAt(26, 1000, 1000));
    }

    [Fact]
    public void HalfwayIsClaimedAtHalfTheRegionsOnce()
    {
        var fog = new PlayerMapFog("test");
        var regions = MapRegions.Get(100);
        int half = PlayerMapFog.HalfwayCount(regions);
        Assert.Equal((regions.Regions.Length + 1) / 2, half);
        foreach (var region in regions.Regions.Take(half - 1)) fog.Reveal(100, region.Id);
        Assert.False(fog.TryClaimHalfway(100)); // one short of half
        fog.Reveal(100, regions.Regions[half - 1].Id);
        Assert.True(fog.TryClaimHalfway(100));
        Assert.False(fog.TryClaimHalfway(100));
        Assert.False(fog.TryClaimCompletion(100)); // the Veil Dust waits for every region
        Assert.True(fog.TakeDirty().Single(d => d.ZoneId == 100).HalfwayRewarded);

        // A zone paid in full before the split has only CompletionRewarded: no second experience payout.
        var old = new PlayerMapFog("test");
        old.Load(new[] { new DOL.Database.DBCharacterMapRegions { ZoneID = 100, Revealed = unchecked((long)regions.AllMask), CompletionRewarded = true } });
        Assert.True(old.IsHalfwayRewarded(100));
        Assert.False(old.TryClaimHalfway(100));

        var reloaded = new PlayerMapFog("test");
        reloaded.Load(new[] { new DOL.Database.DBCharacterMapRegions { ZoneID = 100, Revealed = unchecked((long)regions.AllMask), HalfwayRewarded = true } });
        Assert.False(reloaded.TryClaimHalfway(100));
        Assert.True(reloaded.TryClaimCompletion(100));
    }

    [Fact]
    public void CompletionIsClaimedOnceAndSurvivesAReset()
    {
        var fog = new PlayerMapFog("test");
        var regions = MapRegions.Get(100).Regions;
        foreach (var region in regions.Skip(1)) fog.Reveal(100, region.Id);
        Assert.False(fog.TryClaimCompletion(100)); // one region still hidden
        fog.Reveal(100, regions[0].Id);
        Assert.True(fog.TryClaimCompletion(100));
        Assert.False(fog.TryClaimCompletion(100));

        var saved = fog.TakeDirty().Single(d => d.ZoneId == 100);
        Assert.True(saved.CompletionRewarded);

        fog.ClearZone(100);
        fog.RevealAll(100);
        Assert.False(fog.TryClaimCompletion(100)); // a GM reset does not pay again

        var reloaded = new PlayerMapFog("test");
        reloaded.Load(new[] { new DOL.Database.DBCharacterMapRegions { ZoneID = 100, Revealed = unchecked((long)MapRegions.Get(100).AllMask), CompletionRewarded = true } });
        Assert.False(reloaded.TryClaimCompletion(100));
    }

    [Fact]
    public void CompletionBonusIsAFullQuestCapPricedAtTheZone()
    {
        // A level 10 in a level 8 zone: priced at 10, 60% of the level.
        var low = MapFogRewards.Price(10, 8, 1);
        Assert.Equal(10, low.Level);
        long span10 = DOL.GS.GamePlayer.GetExperienceAmountForLevel(10) - DOL.GS.GamePlayer.GetExperienceAmountForLevel(9);
        Assert.Equal((long)(span10 * 0.6), low.Experience);

        // A level 50 charting a level 8 zone is paid like level 11, not like 50.
        var farmer = MapFogRewards.Price(50, 8, 1);
        Assert.Equal(11, farmer.Level);
        Assert.True(farmer.Money < MapFogRewards.Price(50, 50, 1).Money / 50);

        // 40% of the level from 20 up.
        var mid = MapFogRewards.Price(30, 35, 1);
        long span30 = DOL.GS.GamePlayer.GetExperienceAmountForLevel(30) - DOL.GS.GamePlayer.GetExperienceAmountForLevel(29);
        Assert.Equal((long)(span30 * 0.4), mid.Experience);
        Assert.True(mid.Money > 0);

        // A level 23 in a 10-30 zone (its 90th percentile monster around 28) is paid at 23: 4 bubbles.
        var silvermine = MapFogRewards.Price(23, 28, 1);
        long span23 = DOL.GS.GamePlayer.GetExperienceAmountForLevel(23) - DOL.GS.GamePlayer.GetExperienceAmountForLevel(22);
        Assert.Equal(23, silvermine.Level);
        Assert.Equal((long)(span23 * 0.4), silvermine.Experience);

        // From 40 a zone pays at most 1.5 bubbles of the player's own level.
        long span39 = DOL.GS.GamePlayer.GetExperienceAmountForLevel(39) - DOL.GS.GamePlayer.GetExperienceAmountForLevel(38);
        Assert.Equal((long)(span39 * 0.4), MapFogRewards.Price(39, 50, 1).Experience);
        long span40 = DOL.GS.GamePlayer.GetExperienceAmountForLevel(40) - DOL.GS.GamePlayer.GetExperienceAmountForLevel(39);
        Assert.Equal((long)(span40 * 0.15), MapFogRewards.Price(40, 50, 1).Experience);
        long span44 = DOL.GS.GamePlayer.GetExperienceAmountForLevel(44) - DOL.GS.GamePlayer.GetExperienceAmountForLevel(43);
        Assert.Equal((long)(span44 * 0.15), MapFogRewards.Price(44, 50, 1).Experience);
        // From 45 it is 1 bubble.
        long span45 = DOL.GS.GamePlayer.GetExperienceAmountForLevel(45) - DOL.GS.GamePlayer.GetExperienceAmountForLevel(44);
        Assert.Equal((long)(span45 * 0.10), MapFogRewards.Price(45, 50, 1).Experience);
        long span49 = DOL.GS.GamePlayer.GetExperienceAmountForLevel(49) - DOL.GS.GamePlayer.GetExperienceAmountForLevel(48);
        Assert.Equal((long)(span49 * 0.10), MapFogRewards.Price(49, 50, 1).Experience);
        // A zone priced below the player's level is capped against the player's level, not the zone's.
        Assert.Equal((long)(span49 * 0.10), MapFogRewards.Price(49, 45, 1).Experience);
        // A level 45 in a starter zone keeps the smaller starter-zone amount.
        Assert.True(MapFogRewards.Price(45, 8, 1).Experience < (long)(span40 * 0.15));

        // Veil Dust falls with level, like every dust source.
        Assert.Equal(20, low.VeilDust);
        Assert.Equal(20, farmer.VeilDust);
        Assert.Equal(15, mid.VeilDust);
        Assert.Equal(10, MapFogRewards.Price(50, 48, 1).VeilDust);
    }
}
