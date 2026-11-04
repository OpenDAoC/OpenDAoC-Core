using System;
using System.Collections.Generic;
using System.Numerics;
using DOL.GS;
using DOL.GS.Bots;
using OpenDAoC.Pathing;

namespace Blackthorn.Bots.Tests;

public sealed class BotMovementSafetyTests
{
    [Fact]
    public void DoorMustBeAheadOnTheSameFloorAndNearTheRoute()
    {
        Vector3 position = new(100, 100, 0), waypoint = new(200, 100, 0);
        Assert.True(BotBrain.DoorAhead(position, waypoint, new(150, 110, 0)));
        Assert.False(BotBrain.DoorAhead(position, waypoint, new(50, 100, 0)));
        Assert.False(BotBrain.DoorAhead(position, waypoint, new(150, 190, 0)));
        Assert.False(BotBrain.DoorAhead(position, waypoint, new(150, 100, 101)));
    }

    [Fact]
    public void ClosedBlockingDoorStopsMovementAndOpenDoorAllowsIt()
    {
        Region region = RegionWithZones((0, 100));
        FakePathing pathing = new() { ClosedDoor = true };
        Vector3 start = new(40, 50, 0), end = new(60, 50, 0);

        Assert.False(BotMovementSafety.TryConstrainStep(region, pathing, start, end, true, out _));
        pathing.ClosedDoor = false;
        Assert.True(BotMovementSafety.TryConstrainStep(region, pathing, start, end, true, out Vector3 accepted));
        Assert.Equal(end, accepted);
    }

    private static Region RegionWithZones(params (int X, int Width)[] bounds)
    {
        Region region = new(new RegionData { Id = 42, Name = "movement-safety", Description = "movement-safety" });
        ushort id = 1;
        foreach ((int x, int width) in bounds)
            region.Zones.Add(new Zone(region, id++, "test zone", x, 0, width, 200, 0, false, 0, false, 0, 0, 0, 0, 0, true));
        return region;
    }

    [Fact]
    public void SweptMovementCannotCrossVoidBetweenValidEndpoints()
    {
        Region region = RegionWithZones((0, 100), (101, 100));
        Vector3 start = new(90, 50, 0), end = new(110, 50, 0);
        Assert.NotNull(region.GetZone((int) start.X, (int) start.Y));
        Assert.NotNull(region.GetZone((int) end.X, (int) end.Y));
        Assert.False(BotMovementSafety.TryConstrainStep(region, new FakePathing(), start, end, false, out Vector3 accepted));
        Assert.Equal(start, accepted);
    }

    [Fact]
    public void MovementCannotPublishAnEndpointOutsideEveryZone()
    {
        Region region = RegionWithZones((0, 100));
        Vector3 start = new(90, 50, 0);
        Assert.False(BotMovementSafety.TryConstrainStep(region, new FakePathing(), start, new(110, 50, 0), false, out Vector3 accepted));
        Assert.Equal(start, accepted);
    }

    [Fact]
    public void AutonomousProductionMovementRequiresItsNavmesh()
    {
        Region region = RegionWithZones((0, 100));
        FakePathing pathing = new() { MeshAvailable = false };
        Vector3 start = new(20, 50, 0), end = new(30, 50, 0);
        Assert.False(BotMovementSafety.TryConstrainStep(region, pathing, start, end, true, out Vector3 accepted));
        Assert.Equal(start, accepted);
        Assert.True(BotMovementSafety.TryConstrainStep(region, pathing, start, end, false, out accepted));
        Assert.Equal(end, accepted);
    }

    [Fact]
    public void SurfaceCollisionClipsMovementBeforeAnObstacle()
    {
        Region region = RegionWithZones((0, 100));
        FakePathing pathing = new() { Move = (_, _, end) => new Vector3(Math.Min(60, end.X), end.Y, end.Z) };
        Assert.False(BotMovementSafety.TryConstrainStep(region, pathing, new(40, 50, 0), new(80, 50, 0), true, out Vector3 accepted));
        Assert.Equal(new Vector3(60, 50, 0), accepted);
    }

    [Fact]
    public void ARejectedSurfaceQueryCannotTeleportTheBotToADistantWall()
    {
        Region region = RegionWithZones((0, 100));
        FakePathing pathing = new() { Move = (_, _, _) => new Vector3(80, 80, 0) };
        Vector3 start = new(40, 50, 0);
        Assert.False(BotMovementSafety.TryConstrainStep(region, pathing, start, new(45, 50, 0), true, out Vector3 accepted));
        Assert.Equal(start, accepted);
    }

    [Fact]
    public void SurfaceHeightCorrectionDoesNotExceedTheHorizontalMovementBudget()
    {
        Region region = RegionWithZones((0, 100));
        FakePathing pathing = new() { Move = (_, _, end) => end + new Vector3(0, 0, 20) };
        Assert.True(BotMovementSafety.TryConstrainStep(region, pathing, new(40, 50, 0), new(42, 50, 0), true, out Vector3 accepted));
        Assert.Equal(new Vector3(42, 50, 20), accepted);
    }

    [Fact]
    public void SurfaceSlidingCannotTurnAThroughWallChordIntoAValidStep()
    {
        Region region = RegionWithZones((0, 100));
        FakePathing pathing = new() { Visible = false };
        Vector3 start = new(40, 50, 0);
        Assert.False(BotMovementSafety.TryConstrainStep(region, pathing, start, new(80, 50, 0), true, out Vector3 accepted));
        Assert.Equal(start, accepted);
    }

    [Fact]
    public void MovementCanLeaveAPolygonVertexWhenTheReverseRayVerifiesTheWholeSegment()
    {
        Region region = RegionWithZones((0, 100));
        Vector3 corner = new(40, 50, 0), end = new(42, 52, 0);
        FakePathing pathing = new() { Ray = (start, _) => start != corner };
        Assert.False(pathing.HasLineOfSight(region.Zones[0], corner, end, pathing.DefaultFilters));
        Assert.True(BotMovementSafety.TryConstrainStep(region, pathing, corner, end, true, out Vector3 accepted));
        Assert.Equal(end, accepted);
    }

    [Fact]
    public void AReverseRayCannotPermitSurfaceSlidingAwayFromTheRequestedStep()
    {
        Region region = RegionWithZones((0, 100));
        Vector3 corner = new(40, 50, 0);
        FakePathing pathing = new()
        {
            Ray = (start, _) => start != corner,
            Move = (_, _, end) => end + new Vector3(0, 10, 0)
        };
        Assert.False(BotMovementSafety.TryConstrainStep(region, pathing, corner, new(42, 52, 0), true, out _));
    }

    [Fact]
    public void AReverseRayCannotPermitAnUnrelatedFloor()
    {
        Region region = RegionWithZones((0, 100));
        Vector3 corner = new(40, 50, 0);
        FakePathing pathing = new()
        {
            Ray = (start, _) => start != corner,
            Move = (_, _, end) => end + new Vector3(0, 0, 100)
        };
        Assert.False(BotMovementSafety.TryConstrainStep(region, pathing, corner, new(42, 52, 0), true, out Vector3 accepted));
        Assert.Equal(corner, accepted);
    }

    [Fact]
    public void AValidAdjacentMeshSeamCanBeCrossed()
    {
        Region region = RegionWithZones((0, 100), (100, 100));
        Vector3 end = new(110, 50, 0);
        Assert.True(BotMovementSafety.TryConstrainStep(region, new FakePathing(), new(90, 50, 0), end, true, out Vector3 accepted));
        Assert.Equal(end, accepted);
    }

    [Fact]
    public void AdjacentZoneWithMissingMeshCannotBeEntered()
    {
        Region region = RegionWithZones((0, 100), (100, 100));
        FakePathing pathing = new() { MissingZone = 2 };
        Vector3 start = new(90, 50, 0);
        Assert.False(BotMovementSafety.TryConstrainStep(region, pathing, start, new(110, 50, 0), true, out Vector3 accepted));
        Assert.Equal(start, accepted);
    }

    [Fact]
    public void SurfaceQueryCannotMoveTheBotToAnInvalidZone()
    {
        Region region = RegionWithZones((0, 100));
        FakePathing pathing = new() { Move = (_, _, _) => new Vector3(1000, 50, 0) };
        Vector3 start = new(40, 50, 0);
        Assert.False(BotMovementSafety.TryConstrainStep(region, pathing, start, new(45, 50, 0), true, out Vector3 accepted));
        Assert.Equal(start, accepted);
    }

    [Fact]
    public void ReplotMustKeepAnUnvisitedCornerEvenWhenALaterCornerIsCloseAcrossAWall()
    {
        Vector3 bot = new(0, 0, 0);
        List<Vector3> path = new() { new(50, 100, 0), new(50, 0, 0), new(100, 0, 0) };
        // The previous distance heuristic would remove the first corner in this layout.
        Assert.True(Vector3.Distance(bot, path[1]) <= Vector3.Distance(path[0], path[1]));
        BotMovementSafety.RemoveReachedCorners(path, bot);
        Assert.Equal(3, path.Count);
        Assert.Equal(new Vector3(50, 100, 0), path[0]);
    }

    [Fact]
    public void ReplotCanDiscardOnlyCornersAlreadyReached()
    {
        List<Vector3> path = new() { new(0, 0, 0), new(50, 100, 0), new(50, 0, 0) };
        BotMovementSafety.RemoveReachedCorners(path, Vector3.Zero);
        Assert.Equal(2, path.Count);
        Assert.Equal(new Vector3(50, 100, 0), path[0]);
    }

    [Fact]
    public void VerifiedSeamRemainsPassableWhenCrossedInSmallTicks()
    {
        Region region = RegionWithZones((0, 100), (100, 100));
        FakePathing pathing = ErodedSeam();
        Vector3 start = new(92, 50, 0), end = new(112, 50, 0);
        Assert.False(BotMovementSafety.TryConstrainStep(region, pathing, start, new(96, 50, 0), true, out _));
        Assert.True(BotMovementSafety.TryCreatePortalPassage(region, pathing, start, end, out var passage));
        Vector3 current = start;
        foreach (int x in new[] { 96, 100, 104, 108, 112 })
        {
            Vector3 requested = new(x, 50, 0);
            Assert.True(BotMovementSafety.TryConstrainPortalStep(region, pathing, passage, current, requested, out Vector3 accepted));
            Assert.Equal(requested, accepted);
            Assert.InRange(Vector3.Distance(current, accepted), 0, 4);
            current = accepted;
        }
        Assert.Equal(region.Zones[1], region.GetZone((int)current.X, (int)current.Y));
    }

    [Fact]
    public void ASeamPassageCannotBypassAWallOrMissingDestinationMesh()
    {
        Region region = RegionWithZones((0, 100), (100, 100));
        FakePathing pathing = ErodedSeam();
        pathing.Visible = false;
        Assert.False(BotMovementSafety.TryCreatePortalPassage(region, pathing, new(92, 50, 0), new(112, 50, 0), out _));
        pathing.Visible = true;
        pathing.MissingZone = 2;
        Assert.False(BotMovementSafety.TryCreatePortalPassage(region, pathing, new(92, 50, 0), new(112, 50, 0), out _));
    }

    [Fact]
    public void ASeamPassageCannotBridgeAGapInTheWorld()
    {
        Region region = RegionWithZones((0, 100), (101, 100));
        Assert.False(BotMovementSafety.TryCreatePortalPassage(region, ErodedSeam(), new(92, 50, 0), new(112, 50, 0), out _));
    }

    [Fact]
    public void ASeamPassageCannotBeReusedForADifferentLineOrNavigationRevision()
    {
        Region region = RegionWithZones((0, 100), (100, 100));
        FakePathing pathing = ErodedSeam();
        Vector3 start = new(92, 50, 0);
        Assert.True(BotMovementSafety.TryCreatePortalPassage(region, pathing, start, new(112, 50, 0), out var passage));
        Assert.False(BotMovementSafety.TryConstrainPortalStep(region, pathing, passage, start, new(96, 80, 0), out _));
        pathing.Revision++;
        Assert.False(BotMovementSafety.TryConstrainPortalStep(region, pathing, passage, start, new(96, 50, 0), out _));
    }

    private static FakePathing ErodedSeam() => new()
    {
        Move = (zone, _, end) => new Vector3(zone.ID == 1 ? Math.Min(92, end.X) : Math.Max(108, end.X), end.Y, end.Z),
        Closest = (zone, point) => new Vector3(zone.ID == 1 ? Math.Min(92, point.X) : Math.Max(108, point.X), point.Y, point.Z)
    };

    private sealed class FakePathing : PathfindingMgrBase
    {
        internal bool MeshAvailable = true;
        internal bool Visible = true;
        internal bool ClosedDoor;
        internal Func<Vector3, Vector3, bool> Ray;
        internal ushort MissingZone;
        internal Func<Zone, Vector3, Vector3, Vector3> Move;
        internal Func<Zone, Vector3, Vector3?> Closest;
        internal int Revision;
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => MeshAvailable && zone.ID != MissingZone;
        public override long GetNavigationRevision(Zone zone) => Revision;
        public override Vector3? GetClosestPoint(Zone zone, Vector3 position, float xRange, float yRange, float zRange, EDtPolyFlags[] filters)
            => Closest == null ? position : Closest(zone, position);
        public override Vector3? GetMoveAlongSurface(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters) => Move == null ? end : Move(zone, start, end);
        public override bool HasLineOfSight(Zone zone, Vector3 position, Vector3 target, EDtPolyFlags[] filters)
            => !(ClosedDoor && (filters[1] & EDtPolyFlags.BlockingDoor) != 0 && (position.X - 50) * (target.X - 50) < 0)
                && (Ray?.Invoke(position, target) ?? Visible);
    }
}
