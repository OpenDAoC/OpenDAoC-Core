using System;
using System.Numerics;
using DOL.GS;
using DOL.GS.Bots;
using OpenDAoC.Pathing;

namespace Blackthorn.Bots.Tests;

public sealed class BotZoneNavigationTests
{
    private static Region CreateWorld(int gap = 0, int size = 1000)
    {
        Region region = new(new RegionData { Id = 43, Name = "zone-routes" });
        region.Zones.Add(new Zone(region, 1, "west", 0, 0, size, size, 1, false, 0, false, 0, 0, 0, 0, 0, true));
        region.Zones.Add(new Zone(region, 2, "east", size + gap, 0, size, size, 2, false, 0, false, 0, 0, 0, 0, 0, true));
        return region;
    }

    [Fact]
    public void BorderRouteUsesTheOpeningInsteadOfTheStraightLineThroughAWall()
    {
        Region region = CreateWorld();
        var pathing = new FakePathing { OpeningBelow = 600 };
        Assert.True(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(500, 50, 0), new(1500, 50, 0), pathing, out var portal));
        Assert.True(portal.Exit.Y >= 600);
        Assert.True(portal.Entry.Y >= 600);
        Assert.NotEqual(portal.Exit, portal.Entry);
    }

    [Fact]
    public void FullyBlockedBordersHaveNoInventedCrossing()
    {
        Region region = CreateWorld();
        Assert.False(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(500, 50, 0), new(1500, 50, 0), new FakePathing { OpeningBelow = 2000 }, out _));
    }

    [Fact]
    public void ACoordinateGapBetweenMeshesIsNotAZoneConnection()
    {
        Region region = CreateWorld(1);
        Assert.False(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(500, 50, 0), new(1500, 50, 0), new FakePathing(), out _));
    }

    [Fact]
    public void LargeBordersDoNotRunAFullNativeSearchForEveryImprovingOpening()
    {
        Region region = CreateWorld(size: 65536);
        var pathing = new FakePathing();
        Assert.True(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(65000, 65000, 0), new(66036, 65000, 0), pathing, out var portal));
        Assert.Equal(65056, portal.Exit.Y);
        Assert.InRange(pathing.PathCalls, 2, 6);
    }

    [Fact]
    public void AnUnreachablePreferredOpeningDoesNotHideOtherVerifiedRoutes()
    {
        Region region = CreateWorld(size: 65536);
        var pathing = new FakePathing { UnreachablePortalY = 65056 };
        Assert.True(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(65000, 65000, 0), new(66036, 65000, 0), pathing, out var portal));
        Assert.NotEqual(65056, portal.Exit.Y);
    }

    [Fact]
    public void LowerBoundsAllowAnEarlierOpeningWhoseEndpointSnapsCloser()
    {
        Region region = CreateWorld(size: 65536);
        var pathing = new FakePathing { SnappedPortalY = 64800 };
        Assert.True(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(65000, 64960, 0), new(66036, 64960, 0), pathing, out var portal));
        Assert.Equal(64800, portal.Exit.Y);
    }

    [Fact]
    public void AnEntranceOnADisconnectedDestinationIslandCannotHideAnotherEntrance()
    {
        Region region = CreateWorld();
        var pathing = new FakePathing { DisconnectedEntranceZone = 2, BlockedBeyondX = 1200 };
        Assert.True(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(500, 50, 0), new(1500, 50, 0), pathing, out var portal));
        Assert.True(portal.Entry.Y >= 500);
    }

    [Fact]
    public void AnEntranceOnADisconnectedIntermediateIslandCannotHideAnotherEntrance()
    {
        Region region = CreateWorld();
        region.Zones.Add(new Zone(region, 3, "far east", 2000, 0, 1000, 1000, 3, false, 0, false, 0, 0, 0, 0, 0, true));
        var pathing = new FakePathing { DisconnectedEntranceZone = 2, BlockedBeyondX = 1900 };
        Assert.True(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(500, 50, 0), new(2500, 50, 0), pathing, out var portal));
        Assert.True(portal.Entry.Y >= 500);
    }

    [Fact]
    public void LargeIntermediateBordersDoNotExpandEveryEquivalentEntrance()
    {
        Region region = CreateWorld(size: 65536);
        region.Zones.Add(new Zone(region, 3, "far east", 131072, 0, 65536, 65536, 3, false, 0, false, 0, 0, 0, 0, 0, true));
        var pathing = new FakePathing();
        Assert.True(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(65000, 65000, 0), new(132000, 65000, 0), pathing, out _));
        Assert.InRange(pathing.PathCalls, 1, 2000);
    }

    [Fact]
    public void KnownGroundComponentsAvoidRepeatedFullNativeSearches()
    {
        Region region = CreateWorld(size: 65536);
        region.Zones.Add(new Zone(region, 3, "far east", 131072, 0, 65536, 65536, 3, false, 0, false, 0, 0, 0, 0, 0, true));
        var pathing = new FakePathing { FastComponents = true };
        Assert.True(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(65000, 65000, 0), new(132000, 65000, 0), pathing, out _));
        Assert.True(pathing.PathCalls > 0); // The bot's initial approach is verified.
    }

    [Fact]
    public void GroundComponentsKeepDisconnectedEntrancesSeparate()
    {
        Region region = CreateWorld();
        var pathing = new FakePathing { FastComponents = true, DisconnectedEntranceZone = 2, BlockedBeyondX = 1200 };
        Assert.True(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(500, 50, 0), new(1500, 50, 0), pathing, out var portal));
        Assert.True(portal.Entry.Y >= 500);
        Assert.True(pathing.PathCalls > 0);
    }

    [Fact]
    public void SharedComponentDoesNotMakeAOneNodePartialApproachReachable()
    {
        Region region = CreateWorld();
        var pathing = new FakePathing { FastComponents = true, StalledApproach = true };
        Assert.False(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(500, 50, 0), new(1500, 50, 0), pathing, out _));
    }

    [Fact]
    public void DirectedLinksRetainNativeSearchAcrossDifferentGroundComponents()
    {
        Region region = CreateWorld();
        var pathing = new FakePathing { FastComponents = true, DirectedBridge = true, DisconnectedEntranceZone = 2, BlockedBeyondX = 1200 };
        Assert.True(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(500, 50, 0), new(1500, 50, 0), pathing, out var portal));
        Assert.True(portal.Entry.Y < 500);
        Assert.True(pathing.PathCalls > 0);
    }

    [Fact]
    public void AVerifiedLocalWallPassageCanPrecedeTheNextZoneCrossing()
    {
        Region region = CreateWorld();
        var pathing = new FakePathing { FastComponents = true, DisconnectedEntranceZone = 1, BlockedBeyondX = 500 };
        var bridge = new BotZoneNavigation.Portal(new(350, 64, 0), new(650, 64, 0));
        Assert.True(BotZoneNavigation.TryFindCrossingWithPassages(region.Zones[0], new(50, 50, 0), new(1500, 50, 0), pathing,
            (zone, _) => zone == region.Zones[0] ? new[] { bridge } : Array.Empty<BotZoneNavigation.Portal>(), out var first));
        Assert.Equal(bridge, first);
    }

    [Fact]
    public void ALocalRallyInAnotherMeshComponentCanUseAVerifiedWallPassage()
    {
        Region region = CreateWorld();
        var pathing = new FakePathing { FastComponents = true, DisconnectedEntranceZone = 1, BlockedBeyondX = 500 };
        var bridge = new BotZoneNavigation.Portal(new(350, 64, 0), new(650, 64, 0));
        Assert.True(BotZoneNavigation.TryFindCrossingWithPassages(region.Zones[0], new(50, 50, 0), new(800, 50, 0), pathing,
            (zone, _) => zone == region.Zones[0] ? new[] { bridge } : Array.Empty<BotZoneNavigation.Portal>(), out var first));
        Assert.Equal(bridge, first);
    }

    [Fact]
    public void ALongWalkableRouteCanRequireSeveralNativeSearches()
    {
        Region region = CreateWorld(size: 65536);
        var pathing = new FakePathing { SearchReach = 15000 };
        Assert.True(BotZoneNavigation.FullPathCost(pathing, region.Zones[0], new(1000, 500, 0), new(61000, 500, 0), out float cost));
        Assert.Equal(60000, cost);
        Assert.Equal(4, pathing.PathCalls);
    }

    [Fact]
    public void RepeatedPartialResultsAtARealWallAreStillRejected()
    {
        Region region = CreateWorld(size: 65536);
        var pathing = new FakePathing { BarrierAt = 20000 };
        Assert.False(BotZoneNavigation.FullPathCost(pathing, region.Zones[0], new(1000, 500, 0), new(61000, 500, 0), out _));
        Assert.Equal(2, pathing.PathCalls);
    }

    [Fact]
    public void PartialRouteCyclesCannotConsumeAnUnboundedNumberOfSearches()
    {
        Region region = CreateWorld(size: 65536);
        var pathing = new FakePathing { Cycle = true };
        Assert.False(BotZoneNavigation.FullPathCost(pathing, region.Zones[0], new(1000, 500, 0), new(61000, 500, 0), out _));
        Assert.Equal(2, pathing.PathCalls);
    }

    [Fact]
    public void PartialRouteCannotLeaveTheSourceZoneToBypassItsWall()
    {
        Region region = CreateWorld();
        var pathing = new FakePathing { OutsidePartial = true };
        Assert.False(BotZoneNavigation.FullPathCost(pathing, region.Zones[0], new(500, 500, 0), new(900, 500, 0), out _));
        Assert.Equal(1, pathing.PathCalls);
    }

    [Fact]
    public void PartiesShareVerifiedLegsAfterEnteringTheSamePortal()
    {
        Region region = CreateWorld(size: 65536);
        var pathing = new FakePathing();
        Assert.True(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(65000, 65000, 0), new(66036, 65000, 0), pathing, out _));
        int first = pathing.PathCalls;
        Assert.True(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(65000, 65000, 0), new(66036, 65000, 0), pathing, out _));
        Assert.True(pathing.PathCalls - first < first);
    }

    [Fact]
    public void AChangedNavigationRevisionRechecksSharedPortalLegs()
    {
        Region region = CreateWorld(size: 65536);
        var pathing = new FakePathing();
        Assert.True(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(65000, 65000, 0), new(66036, 65000, 0), pathing, out _));
        int first = pathing.PathCalls;
        pathing.Revision++;
        Assert.True(BotZoneNavigation.TryFindCrossing(region.Zones[0], new(65000, 65000, 0), new(66036, 65000, 0), pathing, out _));
        Assert.Equal(first, pathing.PathCalls - first);
    }

    [Fact]
    public async System.Threading.Tasks.Task NativeZoneSearchesRunOffTheCallingThread()
    {
        Region region = CreateWorld();
        using var entered = new System.Threading.ManualResetEventSlim();
        using var release = new System.Threading.ManualResetEventSlim();
        var pathing = new FakePathing { SearchEntered = entered, ReleaseSearch = release };
        var pending = BotZoneNavigation.FindCrossingInBackground(region.Zones[0], new(500, 500, 0), new(1500, 500, 0), pathing);
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            Assert.False(pending.IsCompleted);
        }
        finally { release.Set(); }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(result.Found);
    }

    private sealed class FakePathing : PathfindingMgrBase
    {
        internal int OpeningBelow;
        internal float? UnreachablePortalY;
        internal float? SnappedPortalY;
        internal int PathCalls;
        internal float SearchReach = float.PositiveInfinity;
        internal float? BarrierAt;
        internal bool Cycle;
        internal bool OutsidePartial;
        internal int Revision;
        internal ushort DisconnectedEntranceZone;
        internal float BlockedBeyondX;
        internal bool FastComponents, DirectedBridge, StalledApproach;
        internal System.Threading.ManualResetEventSlim SearchEntered;
        internal System.Threading.ManualResetEventSlim ReleaseSearch;
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override long GetNavigationRevision(Zone zone) => Revision;
        public override bool TryGetConnectivityComponent(Zone zone, Vector3 point, out ulong component, out bool complete)
        {
            component = zone.ID == DisconnectedEntranceZone && !(point.X < BlockedBeyondX && point.Y < 500) ? 2UL : 1UL;
            complete = !DirectedBridge;
            return FastComponents;
        }
        public override Vector3? GetClosestPoint(Zone zone, Vector3 position, float x, float y, float z, EDtPolyFlags[] filters)
            => position.Y < OpeningBelow ? null : position;
        public override Vector3? GetMoveAlongSurface(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters) => end;
        public override bool HasLineOfSight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters) => true;
        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes)
        {
            PathCalls++;
            if (StalledApproach && zone.ID == 1)
            {
                nodes[0] = new(start, EDtPolyFlags.Walk);
                return new(PathfindingStatus.PartialPathFound, 1);
            }
            if (!DirectedBridge && zone.ID == DisconnectedEntranceZone
                && ((start.X < BlockedBeyondX && start.Y < 500) != (end.X < BlockedBeyondX && end.Y < 500)))
            {
                nodes[0] = new(start, EDtPolyFlags.Walk);
                return new(PathfindingStatus.PartialPathFound, 1);
            }
            if (SearchEntered != null)
            {
                SearchEntered.Set();
                if (!ReleaseSearch.Wait(TimeSpan.FromSeconds(5)))
                    throw new TimeoutException("Test route search was not released.");
            }
            nodes[0] = new(start, EDtPolyFlags.Walk);
            Vector3 endpoint = end;
            PathfindingStatus status = PathfindingStatus.PathFound;
            float distance = Vector3.Distance(start, end);
            if (distance > SearchReach)
            {
                endpoint = start + Vector3.Normalize(end - start) * SearchReach;
                status = PathfindingStatus.PartialPathFound;
            }
            if (BarrierAt.HasValue)
            {
                endpoint = new Vector3(BarrierAt.Value, end.Y, end.Z);
                status = PathfindingStatus.PartialPathFound;
            }
            if (Cycle)
            {
                endpoint = new Vector3(start.X == 1000 ? 2000 : 1000, start.Y, start.Z);
                status = PathfindingStatus.PartialPathFound;
            }
            if (OutsidePartial)
            {
                endpoint = new Vector3(-1, end.Y, end.Z);
                status = PathfindingStatus.PartialPathFound;
            }
            if (zone.ID == 1 && end.Y == UnreachablePortalY) endpoint += new Vector3(0, 128, 0);
            if (zone.ID == 1 && end.Y == SnappedPortalY) endpoint += Vector3.Normalize(start - end) * 31;
            nodes[1] = new(endpoint, EDtPolyFlags.Walk);
            return new(status, 2);
        }
    }
}
