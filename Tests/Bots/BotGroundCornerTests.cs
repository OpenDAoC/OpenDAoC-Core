using System;
using System.Numerics;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;
using OpenDAoC.Pathing;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BotsAdvancePastGroundCornersOnlyWhenTheSurfaceReachesTheirHeight(bool reachable)
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30000, 30000, privLevel: 2);
        IPathfindingMgr original = PathfindingProvider.Instance;
        BotParty party = null;
        try
        {
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 20, eCharacterClass.Armsman,
                out party, out string error), error);
            BotPlayer bot = party.Members[0];
            EnterWorld(bot);
            Vector3 start = new(30000, 30000, 0), corner = new(30000.2f, 30000, 72), goal = new(30100, 30000, 72);
            PathfindingProvider.SetPathfindingMgr(new GroundCornerPathing(corner, reachable));
            bot.OnPositionUpdateFromPacket(start);
            for (int tick = 0; tick < 20; tick++)
            {
                TestWorld.Tick(50);
                bot.Brain.WalkTo(goal, 1, 50);
            }
            if (reachable)
            {
                Assert.True(bot.X > corner.X + 5, $"stalled at {bot.movementComponent.PacketPosition}; {bot.Brain.LastPathInfo}");
                Assert.Equal(corner.Z, bot.movementComponent.PacketPosition.Z);
            }
            else
            {
                Assert.True(bot.movementComponent.PacketPosition.X < corner.X);
                Assert.Equal(start.Z, bot.movementComponent.PacketPosition.Z);
            }
        }
        finally
        {
            PathfindingProvider.SetPathfindingMgr(original);
            if (party != null) AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
        }
    }

    private sealed class GroundCornerPathing(Vector3 corner, bool reachable) : PathfindingMgrBase
    {
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override bool HasLineOfSight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters) => true;
        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end,
            EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes)
        {
            nodes[0] = new(start, EDtPolyFlags.Walk);
            nodes[1] = new(corner, EDtPolyFlags.Walk);
            nodes[2] = new(end, EDtPolyFlags.Walk);
            return new(PathfindingStatus.PathFound, 3);
        }
        public override Vector3? GetMoveAlongSurface(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters)
            => new Vector3(end.X, end.Y, reachable && end.X >= corner.X ? corner.Z : 0);
    }

    [Theory]
    [InlineData(72)]
    [InlineData(-72)]
    [InlineData(0)]
    public void GroundCornerHeightDoesNotConsumeTheBotsHorizontalMovementBudget(int height)
    {
        WithGroundCorner(height, false, bot =>
        {
            Assert.True(bot.X > 30020, $"insufficient ground progress: {bot.X}, {bot.Y}, {bot.Z}; {bot.Brain.LastPathInfo}");
            Assert.Equal(30000, bot.Y);
            Assert.Equal(height, bot.Z);
        });
    }

    [Fact]
    public void AVerticalPathSegmentRetainsItsMovementBudget()
    {
        WithGroundCorner(72, true, bot =>
        {
            Assert.Equal(30000, bot.X);
            Assert.InRange(bot.Z, 1, 71);
        });
    }

    private static void WithGroundCorner(int height, bool vertical, Action<BotPlayer> verify)
    {
        Region region = EnsureWorld();
        long previousTime = TestWorld.GameLoopTime;
        GamePlayer gm = TestWorld.CreatePlayer(region, 30000, 30000, privLevel: 2);
        IPathfindingMgr original = PathfindingProvider.Instance;
        BotParty party = null;
        try
        {
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 20, eCharacterClass.Armsman,
                out party, out string error), error);
            BotPlayer bot = party.Members[0];
            EnterWorld(bot);
            Vector3 corner = new(vertical ? 30000 : 30000.2f, 30000, height), goal = new(30100, 30000, height);
            PathfindingProvider.SetPathfindingMgr(new BudgetCornerPathing(corner));
            bot.OnPositionUpdateFromPacket(new(30000, 30000, 0));
            for (int tick = 0; tick < 5; tick++)
            {
                TestWorld.Tick(50);
                bot.Brain.WalkTo(goal, 1, 50);
            }
            verify(bot);
        }
        finally
        {
            PathfindingProvider.SetPathfindingMgr(original);
            if (party != null) AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }

    private sealed class BudgetCornerPathing(Vector3 corner) : PathfindingMgrBase
    {
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override bool HasLineOfSight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters) => true;
        // Every requested ground step lies on the surface: only the movement budget is under test.
        public override Vector3? GetMoveAlongSurface(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters) => end;
        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end,
            EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes)
        {
            nodes[0] = new(start, EDtPolyFlags.Walk);
            nodes[1] = new(corner, EDtPolyFlags.Walk);
            nodes[2] = new(end, EDtPolyFlags.Walk);
            return new(PathfindingStatus.PathFound, 3);
        }
    }
}
