using System.IO;
using System.Numerics;
using DOL.GS;
using OpenDAoC.Pathing;

namespace Blackthorn.Bots.Tests;

public sealed class ClientZoneBoundaryTests
{
    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 3)]
    [InlineData(2, 3)]
    public void ClientClosureFlagControlsTheLastSegment(int flag, int expected)
    {
        var walls = ClientZoneBoundaries.Read(new StringReader($"{flag},3,0,0,100,0,100,100"), new Vector2(1000, 2000));
        Assert.Equal(expected, walls.Length);
        Assert.Equal(new Vector2(1000, 2000), walls[0].Start);
        Assert.Equal(new Vector2(1100, 2100), walls[1].End);
        if (flag != 0) Assert.Equal(walls[0].Start, walls[^1].End);
    }

    [Fact]
    public void ActualMyrkwoodNorthwestWallDoesNotCloseAcrossItsExit()
    {
        const string row = "0,6,0,35328,1408,34944,2432,34048,2432,32128,2560,30976,2560,0";
        var walls = ClientZoneBoundaries.Read(new StringReader(row), Vector2.Zero);
        Assert.Equal(5, walls.Length);
        Assert.Equal(new Vector2(2560, 0), walls[^1].End);
        Assert.DoesNotContain(walls, wall => wall.Start == new Vector2(2560, 0) && wall.End == new Vector2(0, 35328));
    }

    [Fact]
    public void CsvHeadersAndTrailingPaddingDoNotInvalidateBoundaries()
    {
        var walls = ClientZoneBoundaries.Read(new StringReader("Bounds\nID,Name,Points\n0,2,0,0,100,100, ,\n0,1,5,5"), Vector2.Zero);
        Assert.Single(walls);
    }

    [Fact]
    public void TruncatedBoundaryCoordinatesAreRejected()
        => Assert.Throws<InvalidDataException>(() => ClientZoneBoundaries.Read(new StringReader("0,3,0,0,100,100"), Vector2.Zero));

    private static readonly Vector3[] Square = [new(0, 0, 1000), new(100, 0, 1000), new(100, 100, 1000), new(0, 100, 1000)];

    [Fact]
    public void AWallThroughATerrainPolygonBlocksItRegardlessOfElevation()
        => Assert.True(ClientZoneBoundaries.TouchesPolygon(new(new(-100, 50), new(200, 50)), Square, 0));

    [Fact]
    public void DiagonalWallIntersectionDoesNotClaimItsWholeBoundingBox()
    {
        Assert.True(ClientZoneBoundaries.TouchesPolygon(new(new(-10, -10), new(110, 110)), Square, 0));
        Assert.False(ClientZoneBoundaries.TouchesPolygon(new(new(-100, 50), new(50, 200)), Square, 0));
    }

    [Fact]
    public void CollinearDisjointWallsDoNotBlockUnrelatedTerrain()
        => Assert.False(ClientZoneBoundaries.TouchesPolygon(new(new(200, 0), new(300, 0)), Square, 32));

    [Fact]
    public void WallClearanceLeavesRoomForPlayerBodies()
    {
        Assert.True(ClientZoneBoundaries.TouchesPolygon(new(new(-20, 0), new(-20, 100)), Square, 32));
        Assert.False(ClientZoneBoundaries.TouchesPolygon(new(new(-40, 0), new(-40, 100)), Square, 32));
    }

    [Fact]
    public void DoorAvoidanceCannotReenableClientOrKeepWalls()
    {
        var pathing = new NullPathfindingMgr();
        Assert.Equal(EDtPolyFlags.BlockingZoneBoundary, pathing.DefaultFilters[1] & EDtPolyFlags.BlockingZoneBoundary);
        Assert.Equal(pathing.DefaultFilters[1], pathing.BlockingDoorAvoidanceFilters[1] & pathing.DefaultFilters[1]);
        Assert.Equal(EDtPolyFlags.BlockingDoor, pathing.BlockingDoorAvoidanceFilters[1] & EDtPolyFlags.BlockingDoor);
    }

    [Fact]
    public void DifferentClientAssetFamiliesCannotShareTheWrongBoundaries()
    {
        Assert.Equal(Path.Combine("zone-boundaries", "zone105.csv"), ClientZoneBoundaries.AssetFile("classic", 105));
        Assert.Equal(Path.Combine("zone-boundaries", "frontiers", "zone105.csv"), ClientZoneBoundaries.AssetFile("frontiers", 105));
        Assert.Throws<InvalidDataException>(() => ClientZoneBoundaries.AssetFile("../wrong", 105));
    }
}
