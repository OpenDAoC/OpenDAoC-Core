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
