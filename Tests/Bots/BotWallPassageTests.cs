using System.Numerics;
using DOL.GS;
using DOL.GS.Bots;
using OpenDAoC.Pathing;

namespace Blackthorn.Bots.Tests;

public sealed class BotWallPassageTests
{
    private static readonly ClientZoneBoundaries.Segment[] Walls = [new(new(500, 128), new(500, 1000))];
    private static Region World()
    {
        Region region = new(new RegionData { Id = 46, Name = "literal-wall-gap" });
        region.Zones.Add(new Zone(region, 1, "test", 0, 0, 1000, 1000, 1, false, 0, false, 0, 0, 0, 0, 0, true));
        return region;
    }

    [Fact]
    public void ARealOpeningCanBeWalkedThroughACoarseMaskedPolygon()
    {
        Region region = World();
        var pathing = new MaskedPathing();
        Vector3 start = new(350, 64, 0), end = new(650, 64, 0);
        Assert.False(BotMovementSafety.TryConstrainStep(region, pathing, start, end, true, out _));
        Assert.True(BotWallPassages.TryCreate(region, pathing, start, end, Walls, out var passage));
        Vector3 current = start;
        for (int i = 1; i <= 10; i++)
        {
            Vector3 requested = Vector3.Lerp(start, end, i / 10f);
            Assert.True(BotMovementSafety.TryConstrainPortalStep(region, pathing, passage, current, requested, out var accepted));
            Assert.InRange(Vector3.Distance(current, accepted), 0, 30.01f);
            current = accepted;
        }
        Assert.Equal(end, current);
    }

    [Fact]
    public void AWallSegmentStillBlocksTheRelaxedMask()
        => Assert.False(BotWallPassages.TryCreate(World(), new MaskedPathing(), new(350, 500, 0), new(650, 500, 0), Walls, out _));

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void APassageCannotBridgeMissingGroundOrAnotherFloor(bool missing, bool upperFloor)
        => Assert.False(BotWallPassages.TryCreate(World(), new MaskedPathing { MissingGround = missing, UpperFloor = upperFloor },
            new(350, 64, 0), new(650, 64, 0), Walls, out _));

    [Fact]
    public void GapDiscoveryConnectsComponentsAroundTheActualWallEndpoint()
    {
        Region region = World();
        var passages = BotWallPassages.Build(region.Zones[0], new MaskedPathing(), Walls);
        Assert.Contains(passages, p => p.Exit.X < 500 && p.Entry.X > 500 && p.Exit.Y < 128 && p.Entry.Y < 128);
    }

    [Fact]
    public void NavigationChangesDuringVerificationInvalidateThePassage()
        => Assert.False(BotWallPassages.TryCreate(World(), new MaskedPathing { ChangeRevision = true },
            new(350, 64, 0), new(650, 64, 0), Walls, out _));

    [Fact]
    public void APassageFollowsTheVerifiedGroundAndResumesWithoutWalkingBackToTheStart()
    {
        Region region = World();
        var pathing = new MaskedPathing { Hill = true };
        Vector3 start = new(350, 64, 0), end = new(650, 64, 0);
        Assert.True(BotWallPassages.TryCreate(region, pathing, start, end, Walls, out var passage));
        Vector3 current = start;
        float highest = 0;
        var path = new System.Collections.Generic.List<Vector3>();
        for (int frame = 0; frame < 200 && Vector3.Distance(current, end) > 0.01f; frame++)
        {
            path.Clear();
            BotMovementSafety.AppendPassagePath(path, passage, current);
            Vector3 target = path[0];
            float distance = Vector3.Distance(current, target);
            Vector3 requested = distance <= 3.5f ? target : current + (target - current) / distance * 3.5f;
            Assert.True(BotMovementSafety.TryConstrainPortalStep(region, pathing, passage, current, requested, out var accepted));
            Assert.True(accepted.X >= current.X);
            current = accepted;
            highest = System.Math.Max(highest, current.Z);
        }
        Assert.True(highest > 60);
        Assert.InRange(Vector3.Distance(current, end), 0, 0.01f);
    }

    private sealed class MaskedPathing : PathfindingMgrBase
    {
        internal bool MissingGround, UpperFloor, ChangeRevision, Hill;
        private int _revision;
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override long GetNavigationRevision(Zone zone) => _revision;
        public override Vector3? GetMoveAlongSurface(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters)
            => (filters[1] & EDtPolyFlags.BlockingZoneBoundary) != 0 && start.X < 400 && end.X > 600 ? start : end;
        public override bool TryGetConnectivityComponent(Zone zone, Vector3 point, out ulong component, out bool complete)
        {
            component = point.X < 500 ? 1UL : 2UL;
            complete = true;
            return true;
        }
        public override Vector3? GetClosestPoint(Zone zone, Vector3 point, float x, float y, float z, EDtPolyFlags[] filters)
        {
            if ((filters[1] & EDtPolyFlags.BlockingZoneBoundary) != 0 && point.X >= 400 && point.X <= 600)
                return null;
            if (point.X >= 490 && point.X <= 510)
            {
                if (ChangeRevision) _revision = 1;
                return MissingGround ? null : point + new Vector3(0, 0, UpperFloor ? 2000 : 0);
            }
            return Hill ? new Vector3(point.X, point.Y, 80 * System.MathF.Sin((point.X - 350) / 300 * System.MathF.PI)) : point;
        }
        public override bool HasLineOfSight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters) => true;
    }
}
