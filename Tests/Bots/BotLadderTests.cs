using System;
using System.Numerics;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.Tests.Integration;
using OpenDAoC.Pathing;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void BotsClimbLaddersOnTheirPathLikeNpcs()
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
            Vector3 start = new(30000, 30000, 0), foot = new(30040, 30000, 0), top = new(30040, 30010, 300), goal = new(30100, 30010, 300);
            PathfindingProvider.SetPathfindingMgr(new LadderPathing(foot, top));
            bot.OnPositionUpdateFromPacket(start);

            bool sawClimbingPose = false;
            for (int tick = 0; tick < 200 && bot.X < goal.X - 2; tick++)
            {
                TestWorld.Tick(50);
                if (bot.Brain.IsClimbing)
                {
                    // Climbing returns before the brain thinks, so ticking it here only moves the climb on.
                    bot.Brain.Tick();
                    sawClimbingPose |= (bot.StateFlags & PlayerPositionUpdateHandler.StateFlags.CLIMBING) == PlayerPositionUpdateHandler.StateFlags.CLIMBING;
                }
                else
                    bot.Brain.WalkTo(goal, 1, 50);
            }

            Assert.True(sawClimbingPose, "bot never took the climbing pose");
            Assert.False(bot.Brain.IsClimbing);
            Assert.NotEqual(PlayerPositionUpdateHandler.StateFlags.CLIMBING, bot.StateFlags & PlayerPositionUpdateHandler.StateFlags.CLIMBING);
            Assert.Equal(top.Z, bot.movementComponent.PacketPosition.Z);
            Assert.True(bot.X > goal.X - 10, $"stopped at {bot.movementComponent.PacketPosition}; {bot.Brain.LastPathInfo}");
        }
        finally
        {
            PathfindingProvider.SetPathfindingMgr(original);
            if (party != null) AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }

    /// <summary>
    /// Two floors joined by one off-mesh link: the surface never changes floor, as a navmesh
    /// surface query would not, so only the link gets a bot up.
    /// </summary>
    private sealed class LadderPathing(Vector3 foot, Vector3 top) : PathfindingMgrBase
    {
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override bool HasLineOfSight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters) => true;
        public override Vector3? GetMoveAlongSurface(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters)
            => new Vector3(end.X, end.Y, start.Z);
        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end,
            EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes)
        {
            if (start.Z >= top.Z - 1)
            {
                nodes[0] = new(start, EDtPolyFlags.Walk);
                nodes[1] = new(end, EDtPolyFlags.Walk);
                return new(PathfindingStatus.PathFound, 2);
            }
            nodes[0] = new(start, EDtPolyFlags.Walk);
            nodes[1] = new(foot, EDtPolyFlags.Jump);
            nodes[2] = new(top, EDtPolyFlags.Walk);
            nodes[3] = new(end, EDtPolyFlags.Walk);
            return new(PathfindingStatus.PathFound, 4);
        }
    }
}
