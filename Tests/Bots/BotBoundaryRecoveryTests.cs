using System;
using System.Numerics;
using DOL.GS;
using DOL.GS.Bots;
using OpenDAoC.Pathing;

namespace Blackthorn.Bots.Tests;

public sealed class BotBoundaryRecoveryTests
{
    private static Region World()
    {
        Region region = new(new RegionData { Id = 44, Name = "boundary-recovery" });
        region.Zones.Add(new Zone(region, 1, "test", 0, 0, 2000, 2000, 1, false, 0, false, 0, 0, 0, 0, 0, true));
        return region;
    }

    [Fact]
    public void AStrandedBotCanWalkOutOfACoarseMaskedPolygonWithoutTeleporting()
    {
        Region region = World();
        var pathing = new RecoveryPathing();
        Vector3 start = new(20, 50, 0);
        Assert.True(BotBoundaryRecovery.TryFindPassage(region, pathing, start, out bool needsRecovery, out var passage));
        Assert.True(needsRecovery);
        Assert.Equal(new Vector3(60, 50, 0), passage.End);
        Vector3 current = start;
        for (int i = 1; i <= 10; i++)
        {
            Vector3 wanted = Vector3.Lerp(start, passage.End, i / 10f);
            Assert.True(BotMovementSafety.TryConstrainPortalStep(region, pathing, passage, current, wanted, out var accepted));
            Assert.InRange(Vector3.Distance(current, accepted), 0, 4.01f);
            current = accepted;
        }
        Assert.Equal(passage.End, current);
    }

    [Fact]
    public void RecoveryCannotCrossAnObstacleEvenWhenTheCoarseMaskIsRelaxed()
    {
        Assert.False(BotBoundaryRecovery.TryFindPassage(World(), new RecoveryPathing { Visible = false }, new(20, 50, 0), out bool needsRecovery, out _));
        Assert.True(needsRecovery);
    }

    [Fact]
    public void RecoveryDoesNotInventMissingTerrain()
    {
        Assert.False(BotBoundaryRecovery.TryFindPassage(World(), new RecoveryPathing { Terrain = false }, new(20, 50, 0), out bool needsRecovery, out _));
        Assert.False(needsRecovery);
    }

    [Fact]
    public void ADisconnectedFloorCannotBeUsedAsTheRecoveryEndpoint()
    {
        Assert.False(BotBoundaryRecovery.TryFindPassage(World(), new RecoveryPathing { Connected = false }, new(20, 50, 0), out bool needsRecovery, out _));
        Assert.True(needsRecovery);
    }

    [Fact]
    public void AValidPositionDoesNotActivateRecovery()
    {
        Assert.False(BotBoundaryRecovery.TryFindPassage(World(), new RecoveryPathing(), new(70, 50, 0), out bool needsRecovery, out _));
        Assert.False(needsRecovery);
    }

    private sealed class RecoveryPathing : PathfindingMgrBase
    {
        internal bool Visible = true, Terrain = true, Connected = true;
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override Vector3? GetClosestPoint(Zone zone, Vector3 point, float x, float y, float z, EDtPolyFlags[] filters)
        {
            if (!Terrain)
                return null;
            if ((filters[1] & EDtPolyFlags.BlockingZoneBoundary) == 0 || point.X >= 60)
                return point;
            return x >= 60 - point.X ? new Vector3(60, point.Y, point.Z) : null;
        }
        public override bool HasLineOfSight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters) => Visible;
        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes)
        {
            nodes[0] = new(start, EDtPolyFlags.Walk);
            nodes[1] = new(end, EDtPolyFlags.Walk);
            return new(Connected ? PathfindingStatus.PathFound : PathfindingStatus.PartialPathFound, 2);
        }
    }
}
