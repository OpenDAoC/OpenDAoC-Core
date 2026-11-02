using System;
using System.Numerics;
using System.Reflection;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;
using OpenDAoC.Pathing;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASafeSpotSearchRejectsADisconnectedGroundIsland(bool directedLinksElsewhere)
    {
        Region region = EnsureWorld();
        GamePlayer fallen = TestWorld.CreatePlayer(region, 30_000, 30_000);
        IPathfindingMgr original = PathfindingProvider.Instance;
        try
        {
            PathfindingProvider.SetPathfindingMgr(new RecoveryIslandPathing(directedLinksElsewhere));
            Assert.Null(BotParty.SnapToMesh(fallen, new Vector3(30_100, 30_000, 0)));
            Assert.NotNull(BotParty.SnapToMesh(fallen, new Vector3(30_010, 30_000, 0)));
            // Explicit town arrival is a separate destination, rather than a nearby walking search.
            Assert.NotNull(BotParty.SnapToMesh(region, new Vector3(30_100, 30_000, 0)));
        }
        finally
        {
            PathfindingProvider.SetPathfindingMgr(original);
            fallen.Delete();
        }
    }

    private sealed class RecoveryIslandPathing(bool directedLinksElsewhere) : PathfindingMgrBase
    {
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override bool TryGetConnectivityComponent(Zone zone, Vector3 position, out ulong component, out bool complete)
        {
            component = position.X < 30_032 ? 1UL : 2UL;
            complete = !directedLinksElsewhere;
            return true;
        }
    }

    [Fact]
    public void AGroupArrivalKeepsEveryMemberOnTheValidatedLedge()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        IPathfindingMgr original = PathfindingProvider.Instance;
        BotParty party = null;
        try
        {
            Assert.True(AutoBotManager.TrySpawn(gm, 4, eRealm.Albion, 40, null, out party, out string error), error);
            foreach (BotPlayer bot in party.Members) EnterWorld(bot);
            var pathing = new ArrivalLedgePathing();
            PathfindingProvider.SetPathfindingMgr(pathing);
            WorldPoint destination = new(region.ID, new Vector3(30_000, 31_000, 0));
            typeof(BotParty).GetMethod("MoveEveryone", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(party, [destination]);
            foreach (BotPlayer bot in party.Members)
                Assert.NotNull(pathing.GetClosestPoint(bot.CurrentZone, bot.movementComponent.PacketPosition, 2, 2, 64, pathing.DefaultFilters));
        }
        finally
        {
            PathfindingProvider.SetPathfindingMgr(original);
            if (party != null) AutoBotManager.Delete(party);
            gm.Delete();
        }
    }

    private sealed class ArrivalLedgePathing : PathfindingMgrBase
    {
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override Vector3? GetClosestPoint(Zone zone, Vector3 point, float x, float y, float z, EDtPolyFlags[] filters)
            => Math.Abs(point.X - 30_000) <= 4 ? point : null;
    }

    [Fact]
    public void AVerifiedWallPassageResumesAfterAStopWithoutRestartingItsPath()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        IPathfindingMgr original = PathfindingProvider.Instance;
        BotParty party = null;
        try
        {
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 40, null, out party, out string error), error);
            BotPlayer bot = party.Members[0];
            EnterWorld(bot);
            PathfindingProvider.SetPathfindingMgr(new NarrowCorridorPathing());
            Vector3 start = new(30_000.75f, 30_000.25f, bot.Z), goal = start + new Vector3(0, 400, 0);
            bot.OnPositionUpdateFromPacket(start);
            for (int tick = 0; tick < 10; tick++)
            {
                TestWorld.Tick(50);
                bot.Brain.WalkStraightTo(goal, 0, 50);
            }
            Vector3 paused = bot.movementComponent.PacketPosition;
            Assert.True(paused.Y > start.Y + 40);
            bot.Brain.Halt(); // A support spell pauses walking in the same way.
            Assert.Equal(paused, bot.movementComponent.PacketPosition);
            typeof(BotBrain).GetField("_nextThink", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(bot.Brain, GameLoop.GameLoopTime);
            typeof(BotBrain).GetField("_needsGroundSnap", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(bot.Brain, false);
            bot.Brain.Tick();
            for (int tick = 0; tick < 10; tick++)
            {
                TestWorld.Tick(50);
                bot.Brain.Tick();
            }
            Assert.True(bot.Y > paused.Y + 40, bot.Brain.LastPathInfo);
            Assert.Equal(start.X, bot.movementComponent.PacketPosition.X);
        }
        finally
        {
            PathfindingProvider.SetPathfindingMgr(original);
            if (party != null) AutoBotManager.Delete(party);
            gm.Delete();
        }
    }

    [Fact]
    public void BotMovementPreservesFractionalMeshPositionAcrossStepsStopsAndHeartbeats()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        IPathfindingMgr original = PathfindingProvider.Instance;
        BotParty party = null;
        try
        {
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 40, null, out party, out string error), error);
            BotPlayer bot = party.Members[0];
            EnterWorld(bot);
            PathfindingProvider.SetPathfindingMgr(new NarrowCorridorPathing());
            Vector3 start = new(30_000.75f, 30_000.25f, bot.Z + 0.5f);
            bot.OnPositionUpdateFromPacket(start);
            Vector3 goal = start + new Vector3(0, 1000, 0);
            bot.Brain.WalkTo(goal, 1, 50);
            for (int tick = 0; tick < 30; tick++)
            {
                TestWorld.Tick(50);
                bot.Brain.WalkTo(goal, 1, 50);
            }
            Assert.True(bot.Y > start.Y + 100, bot.Brain.LastPathInfo);
            Assert.Equal(start.X, bot.movementComponent.PacketPosition.X);
            Assert.Equal(start.Z, bot.movementComponent.PacketPosition.Z);

            Vector3 stopped = bot.movementComponent.PacketPosition;
            bot.Brain.Halt();
            Assert.Equal(stopped, bot.movementComponent.PacketPosition);
            typeof(BotBrain).GetField("_nextThink", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(bot.Brain, long.MaxValue);
            typeof(BotBrain).GetField("_needsGroundSnap", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(bot.Brain, false);
            TestWorld.Tick(1001);
            bot.Brain.Tick();
            Assert.Equal(stopped, bot.movementComponent.PacketPosition);

            Assert.True(bot.MoveTo(region.ID, 31_000, 31_000, bot.Z, 0));
            Assert.Equal(new Vector3(bot.X, bot.Y, bot.Z), bot.movementComponent.PacketPosition);
        }
        finally
        {
            PathfindingProvider.SetPathfindingMgr(original);
            if (party != null)
                AutoBotManager.Delete(party);
            gm.Delete();
        }
    }

    private sealed class NarrowCorridorPathing : PathfindingMgrBase
    {
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override bool HasLineOfSight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters)
            => start.X >= 30_000.5f && start.X <= 30_000.9f && end.X >= 30_000.5f && end.X <= 30_000.9f;
        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes)
        {
            nodes[0] = new(start, EDtPolyFlags.Walk);
            nodes[1] = new(end, EDtPolyFlags.Walk);
            return new(PathfindingStatus.PathFound, 2);
        }
    }
}
