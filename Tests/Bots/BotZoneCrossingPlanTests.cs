using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS;
using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

public sealed class BotZoneCrossingPlanTests
{
    private static Region World()
    {
        Region region = new(new RegionData { Id = 44, Name = "straddling-party" });
        for (ushort id = 1; id <= 3; id++)
            region.Zones.Add(new Zone(region, id, "test", (id - 1) * 100, 0, 100, 200, id, false, 0, false, 0, 0, 0, 0, 0, true));
        return region;
    }

    [Fact]
    public void MembersOnOppositeSidesDoNotReplaceEachOthersPendingSearches()
    {
        Region world = World();
        var tasks = new Dictionary<Zone, TaskCompletionSource<BotZoneNavigation.CrossingResult>>();
        int searches = 0;
        var plans = new BotZoneCrossingPlans((zone, _, _, _, _) =>
        {
            searches++;
            var task = new TaskCompletionSource<BotZoneNavigation.CrossingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            tasks[zone] = task;
            return task.Task;
        });
        var pathing = new NullPathfindingMgr();
        Vector3 goal = new(250, 50, 0);
        for (int frame = 0; frame < 8; frame++)
        {
            Assert.False(plans.TryGet(world.Zones[0], new(90, 50, 0), goal, pathing, frame, true, out _));
            Assert.False(plans.TryGet(world.Zones[1], new(110, 50, 0), goal, pathing, frame, true, out _));
        }
        Assert.Equal(2, searches);
        Assert.True(plans.IsPending(world.Zones[0]));
        Assert.True(plans.IsPending(world.Zones[1]));
        var first = new BotZoneNavigation.Portal(new(92, 50, 0), new(108, 50, 0));
        tasks[world.Zones[0]].SetResult(new(true, first));
        Assert.True(plans.TryGet(world.Zones[0], new(92, 50, 0), goal, pathing, 10, true, out var crossing));
        Assert.Equal(first, crossing);
        Assert.True(plans.IsPending(world.Zones[1]));
        tasks[world.Zones[1]].SetResult(new(true, new(new(192, 50, 0), new(208, 50, 0))));
        Assert.True(plans.TryGet(world.Zones[1], new(110, 50, 0), goal, pathing, 11, true, out crossing));
        Assert.Equal(208, crossing.Entry.X);
        Assert.True(plans.TryGet(world.Zones[0], new(92, 50, 0), goal, pathing, 12, true, out crossing));
        Assert.Equal(first, crossing);
        Assert.Equal(2, searches);
    }

    [Fact]
    public void AChangedGoalCancelsTheOldRequestWithoutReusingItsResult()
    {
        Region world = World();
        var tokens = new List<CancellationToken>();
        var tasks = new List<TaskCompletionSource<BotZoneNavigation.CrossingResult>>();
        var plans = new BotZoneCrossingPlans((_, _, _, _, token) =>
        {
            tokens.Add(token);
            var task = new TaskCompletionSource<BotZoneNavigation.CrossingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            tasks.Add(task);
            return task.Task;
        });
        var pathing = new NullPathfindingMgr();
        Assert.False(plans.TryGet(world.Zones[0], new(90, 50, 0), new(250, 50, 0), pathing, 0, true, out _));
        Assert.False(plans.TryGet(world.Zones[0], new(90, 50, 0), new(250, 100, 0), pathing, 1, true, out _));
        Assert.True(tokens[0].IsCancellationRequested);
        Assert.False(tokens[1].IsCancellationRequested);
        tasks[0].SetResult(new(true, new(new(92, 50, 0), new(108, 50, 0))));
        Assert.False(plans.TryGet(world.Zones[0], new(90, 50, 0), new(250, 100, 0), pathing, 2, true, out _));
        tasks[1].SetResult(new(true, new(new(92, 100, 0), new(108, 100, 0))));
        Assert.True(plans.TryGet(world.Zones[0], new(90, 50, 0), new(250, 100, 0), pathing, 3, true, out var result));
        Assert.Equal(100, result.Entry.Y);
    }

    [Fact]
    public void MembersAcrossAnInternalWallGapKeepIndependentRouteRequests()
    {
        Region world = World();
        var tasks = new List<TaskCompletionSource<BotZoneNavigation.CrossingResult>>();
        var plans = new BotZoneCrossingPlans((_, _, _, _, _) =>
        {
            var task = new TaskCompletionSource<BotZoneNavigation.CrossingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            tasks.Add(task);
            return task.Task;
        });
        var pathing = new ComponentPathing();
        for (int frame = 0; frame < 8; frame++)
        {
            Assert.False(plans.TryGet(world.Zones[0], new(10, 50, 0), new(250, 50, 0), pathing, frame, true, out _));
            Assert.False(plans.TryGet(world.Zones[0], new(90, 50, 0), new(250, 50, 0), pathing, frame, true, out _));
        }
        Assert.Equal(2, tasks.Count);
        tasks[0].SetResult(new(true, new(new(10, 50, 0), new(90, 50, 0))));
        Assert.True(plans.TryGet(world.Zones[0], new(10, 50, 0), new(250, 50, 0), pathing, 10, true, out var first));
        Assert.Equal(90, first.Entry.X);
        Assert.True(plans.IsPending(world.Zones[0]));
        tasks[1].SetResult(new(true, new(new(92, 50, 0), new(108, 50, 0))));
        Assert.True(plans.TryGet(world.Zones[0], new(90, 50, 0), new(250, 50, 0), pathing, 11, true, out var second));
        Assert.Equal(108, second.Entry.X);
    }

    [Fact]
    public void AGoalDriftingALittleOrANavmeshChangeDoNotRestartTheSearch()
    {
        Region world = World();
        var tokens = new List<CancellationToken>();
        var tasks = new List<TaskCompletionSource<BotZoneNavigation.CrossingResult>>();
        var plans = new BotZoneCrossingPlans((_, _, _, _, token) =>
        {
            tokens.Add(token);
            var task = new TaskCompletionSource<BotZoneNavigation.CrossingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            tasks.Add(task);
            return task.Task;
        });
        var pathing = new RevisionPathing();
        Vector3 here = new(10, 50, 0);
        // A leader walking a little (10 of 240 to go) and a door opening keep the search running.
        Assert.False(plans.TryGet(world.Zones[0], here, new(250, 50, 0), pathing, 0, true, out _));
        pathing.Revision++;
        Assert.False(plans.TryGet(world.Zones[0], here, new(250, 60, 0), pathing, 1, true, out _));
        Assert.Single(tokens);
        Assert.False(tokens[0].IsCancellationRequested);

        tasks[0].SetResult(new(true, new(new(92, 50, 0), new(108, 50, 0))));
        Assert.True(plans.TryGet(world.Zones[0], here, new(250, 60, 0), pathing, 2, true, out var crossing));
        Assert.Equal(92, crossing.Exit.X);
        // The answer stands through further door changes for a while, then is asked again.
        pathing.Revision++;
        Assert.True(plans.TryGet(world.Zones[0], here, new(250, 60, 0), pathing, 2 + BotZoneCrossingPlans.RevisionGraceMilliseconds - 1, true, out _));
        Assert.Single(tokens);
        Assert.False(plans.TryGet(world.Zones[0], here, new(250, 60, 0), pathing, 2 + BotZoneCrossingPlans.RevisionGraceMilliseconds, true, out _));
        Assert.Equal(2, tokens.Count);
    }

    [Fact]
    public async Task ASupersededSearchEndsWithoutThrowing()
    {
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();
        BotZoneNavigation.CrossingResult result = await BotZoneNavigation.FindCrossingRequest(World().Zones[0], new(10, 50, 0), new(250, 50, 0),
            new NullPathfindingMgr(), cancelled.Token);
        Assert.False(result.Found);
    }

    private sealed class RevisionPathing : PathfindingMgrBase
    {
        public long Revision;
        public override long GetNavigationRevision(Zone zone) => Revision;
    }

    private sealed class ComponentPathing : PathfindingMgrBase
    {
        public override bool TryGetConnectivityComponent(Zone zone, Vector3 position, out ulong component, out bool complete)
        {
            component = position.X < 50 ? 1UL : 2UL;
            complete = true;
            return true;
        }
    }
}
