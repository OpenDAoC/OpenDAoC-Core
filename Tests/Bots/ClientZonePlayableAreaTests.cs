using System.IO;
using System.Numerics;
using DOL.GS;
using OpenDAoC.Pathing;

namespace Blackthorn.Bots.Tests;

public sealed class ClientZonePlayableAreaTests
{
    [Fact]
    public void TheDominantPlayableFaceExcludesClosedWallEnclosures()
    {
        var walls = ClientZoneBoundaries.Read(new StringReader("0,2,95,0,95,100\n0,5,20,20,40,20,40,40,20,40,20,20"), Vector2.Zero);
        var area = ClientZoneBoundaries.BuildPlayableArea(walls, 100, 100);
        Assert.NotEmpty(area.Outer);
        Assert.Single(area.Holes);
        Assert.True(ClientZoneBoundaries.ContainsPlayableArea(area, new(60, 50)));
        Assert.False(ClientZoneBoundaries.ContainsPlayableArea(area, new(30, 30)));
        Assert.False(ClientZoneBoundaries.ContainsPlayableArea(area, new(97, 50)));
    }

    [Fact]
    public void ClosedEnclosuresCannotGuessAPlayableFaceWithoutADominantArea()
    {
        var walls = ClientZoneBoundaries.Read(new StringReader("0,5,5,5,95,5,95,95,5,95,5,5"), Vector2.Zero);
        Assert.Empty(ClientZoneBoundaries.BuildPlayableArea(walls, 100, 100).Outer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInitialPositionInsideAClosedWallUsesTheExteriorGround(bool clockwise)
    {
        Vector2[] hole = clockwise ? [new(10, 10), new(90, 10), new(90, 90), new(10, 90)]
            : [new(10, 10), new(10, 90), new(90, 90), new(90, 10)];
        var area = new ClientZoneBoundaries.PlayableArea([new(0, 0), new(200, 0), new(200, 200), new(0, 200)], [hole]);
        Region region = new(new RegionData { Id = 46, Name = "closed-wall-repair" });
        Zone zone = new(region, 1, "test", 0, 0, 200, 200, 1, false, 0, false, 0, 0, 0, 0, 0, true);
        region.Zones.Add(zone);
        Assert.True(ClientZoneBoundaries.TryRepairPositionWithinArea(zone, new SpawnPathing(), new(50, 50, 0), area, out var corrected));
        Assert.True(ClientZoneBoundaries.ContainsPlayableArea(area, new(corrected.X, corrected.Y)));
        Assert.InRange(Vector3.Distance(new(50, 50, 0), corrected), 1, 150);
    }

    [Fact]
    public void APointInsideTheRectangleCanBeOutsideTheActualPlayableWalls()
    {
        var walls = ClientZoneBoundaries.Read(new StringReader("0,2,90,0,90,100"), Vector2.Zero);
        var polygon = ClientZoneBoundaries.BuildPlayableOutline(walls, 100, 100);
        Assert.NotEmpty(polygon);
        Assert.True(ClientZoneBoundaries.ContainsPlayableOutline(polygon, new(50, 50)));
        Assert.False(ClientZoneBoundaries.ContainsPlayableOutline(polygon, new(95, 50)));
        Assert.True(ClientZoneBoundaries.ContainsPlayableOutline(polygon, new(50, 0))); // An opening to the adjoining zone.
    }

    [Fact]
    public void TheActualMyrkwoodSavedPositionIsOutsideItsPlayableOutline()
    {
        const string rows = "0,29,30208,0,32384,2560,36352,2560,43008,2560,57088,2560,60672,2560,61760,2560,62720,2688,64000,3072,64000,20992,64128,27776,64000,34560,64000,42368,64000,53760,64000,60928,64000,62464,63744,63616,62080,64256,27648,64512,15360,64512,6144,64128,3968,63360,2816,62080,2560,60544,2432,57856,1920,55168,1024,54272,640,53888,0,53766\n0,6,0,35328,1408,34944,2432,34048,2432,32128,2560,30976,2560,0";
        var polygon = ClientZoneBoundaries.BuildPlayableOutline(ClientZoneBoundaries.Read(new StringReader(rows), Vector2.Zero), 65536, 65536);
        Assert.NotEmpty(polygon);
        Assert.False(ClientZoneBoundaries.ContainsPlayableOutline(polygon, new(39404.44f, 64994.56f)));
        Assert.True(ClientZoneBoundaries.ContainsPlayableOutline(polygon, new(19252, 61095)));
        Assert.True(ClientZoneBoundaries.ContainsPlayableOutline(polygon, new(0, 45000)));
    }

    [Theory]
    [InlineData("1,4,20,20,40,20,40,40,20,40")]
    [InlineData("0,2,50,0,50,100")]
    [InlineData("0,2,101,0,90,100")]
    [InlineData("0,2,10,0,90,100\n0,2,90,0,10,100")]
    public void AmbiguousOrUnsupportedWallsDoNotGuessWhichSideIsPlayable(string rows)
        => Assert.Empty(ClientZoneBoundaries.BuildPlayableOutline(ClientZoneBoundaries.Read(new StringReader(rows), Vector2.Zero), 100, 100));

    [Fact]
    public void APlanarBoundaryBranchCanStillIdentifyTheDominantPlayableFace()
    {
        var walls = ClientZoneBoundaries.Read(new StringReader("0,3,90,0,90,50,90,100\n0,2,90,50,100,50"), Vector2.Zero);
        var polygon = ClientZoneBoundaries.BuildPlayableOutline(walls, 100, 100);
        Assert.NotEmpty(polygon);
        Assert.True(ClientZoneBoundaries.ContainsPlayableOutline(polygon, new(50, 50)));
        Assert.False(ClientZoneBoundaries.ContainsPlayableOutline(polygon, new(95, 75)));
    }

    [Fact]
    public void InitialPositionRepairUsesNearbyTerrainInsideThePlayableFace()
    {
        Zone zone = World();
        Vector2[] polygon = [new(0, 0), new(90, 0), new(90, 100), new(0, 100)];
        Vector3 invalid = new(95, 50, 0);
        Assert.True(ClientZoneBoundaries.TryRepairPositionWithinOutline(zone, new SpawnPathing(), invalid, polygon, out var corrected));
        Assert.True(ClientZoneBoundaries.ContainsPlayableOutline(polygon, new(corrected.X, corrected.Y)));
        Assert.InRange(Vector3.Distance(invalid, corrected), 1, 100);
        Assert.NotEqual(invalid, corrected);
    }

    [Fact]
    public void AValidInitialPositionRemainsUnchanged()
    {
        Vector2[] polygon = [new(0, 0), new(90, 0), new(90, 100), new(0, 100)];
        Vector3 valid = new(50, 50, 0);
        Assert.False(ClientZoneBoundaries.TryRepairPositionWithinOutline(World(), new SpawnPathing(), valid, polygon, out var corrected));
        Assert.Equal(valid, corrected);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void InitialPositionRepairCannotInventTerrainOrChooseAnUnrelatedFloor(bool missing, bool otherFloor)
    {
        Vector2[] polygon = [new(0, 0), new(90, 0), new(90, 100), new(0, 100)];
        Vector3 invalid = new(95, 50, 0);
        Assert.False(ClientZoneBoundaries.TryRepairPositionWithinOutline(World(), new SpawnPathing { Missing = missing, OtherFloor = otherFloor }, invalid, polygon, out var corrected));
        Assert.Equal(invalid, corrected);
    }

    private static Zone World()
    {
        Region region = new(new RegionData { Id = 45, Name = "spawn-repair" });
        Zone zone = new(region, 1, "test", 0, 0, 100, 100, 1, false, 0, false, 0, 0, 0, 0, 0, true);
        region.Zones.Add(zone);
        return zone;
    }

    private sealed class SpawnPathing : PathfindingMgrBase
    {
        internal bool Missing, OtherFloor;
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override Vector3? GetClosestPoint(Zone zone, Vector3 point, float x, float y, float z, EDtPolyFlags[] filters)
            => Missing ? null : point + new Vector3(0, 0, OtherFloor ? 2000 : 0);
        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters, System.Span<WrappedPathfindingNode> nodes)
        {
            if (OtherFloor) return new(PathfindingStatus.NavmeshUnavailable, 0);
            nodes[0] = new(start, EDtPolyFlags.Walk);
            nodes[1] = new(end, EDtPolyFlags.Walk);
            return new(PathfindingStatus.PathFound, 2);
        }
    }
}
