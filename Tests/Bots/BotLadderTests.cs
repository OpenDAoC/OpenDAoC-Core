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

    // Node sequences Detour returned for the Odin's Gate tower ladder (zone 115, 648512,583472).
    private static readonly WrappedPathfindingNode[] TopToLadderFoot =
    [
        new(new(648534, 583507, 7888), EDtPolyFlags.Walk),
        new(new(648528, 583491, 7881), EDtPolyFlags.Jump),
        new(new(648512, 583472, 7086), EDtPolyFlags.Walk | EDtPolyFlags.Jump),
        new(new(648505, 583470, 7090), EDtPolyFlags.Walk | EDtPolyFlags.Jump),
    ];
    private static readonly WrappedPathfindingNode[] TopDownAndAway =
    [
        new(new(648534, 583507, 7888), EDtPolyFlags.Walk),
        new(new(648528, 583491, 7881), EDtPolyFlags.Jump),
        new(new(648512, 583472, 7086), EDtPolyFlags.Walk | EDtPolyFlags.Jump),
        new(new(648499, 583470, 7099), EDtPolyFlags.Walk | EDtPolyFlags.Jump),
        new(new(648318, 583491, 7086), EDtPolyFlags.Walk),
    ];
    private static readonly WrappedPathfindingNode[] GroundCornerThenUp =
    [
        new(new(648434, 583313, 7087), EDtPolyFlags.Walk),
        new(new(648499, 583445, 7097), EDtPolyFlags.Walk | EDtPolyFlags.Jump),
        new(new(648512, 583472, 7086), EDtPolyFlags.Jump),
        new(new(648528, 583491, 7881), EDtPolyFlags.Walk),
        new(new(648534, 583507, 7888), EDtPolyFlags.Walk),
    ];

    [Fact]
    public void ALadderLinkIsOnlyTheConnectionNotTheFlaggedGroundAroundIt()
    {
        Vector3 top = new(648528, 583491, 7881), foot = new(648512, 583472, 7086);
        foreach (WrappedPathfindingNode[] nodes in new[] { TopToLadderFoot, TopDownAndAway })
        {
            var links = BotBrain.FindLinks(nodes, nodes.Length);
            Assert.NotNull(links);
            BotBrain.OffMeshLink link = Assert.Single(links);
            Assert.Equal(top, link.From);
            Assert.Equal(foot, link.To);
            Assert.True(link.IsLadder);
        }

        var up = BotBrain.FindLinks(GroundCornerThenUp, GroundCornerThenUp.Length);
        Assert.NotNull(up);
        Assert.Equal(new BotBrain.OffMeshLink(foot, top), Assert.Single(up));
    }

    [Fact]
    public void ARunOfJumpNodesWithoutAConnectionReachesThePathEnd()
    {
        WrappedPathfindingNode[] nodes =
        [
            new(new(0, 0, 300), EDtPolyFlags.Walk),
            new(new(10, 0, 300), EDtPolyFlags.Walk | EDtPolyFlags.Jump),
            new(new(10, 0, 0), EDtPolyFlags.Walk | EDtPolyFlags.Jump),
        ];
        var links = BotBrain.FindLinks(nodes, nodes.Length);
        Assert.NotNull(links);
        Assert.Equal(new BotBrain.OffMeshLink(new(10, 0, 300), new(10, 0, 0)), Assert.Single(links));
        Assert.Null(BotBrain.FindLinks(nodes, 2)); // A path ending on the link start has nothing to climb.
    }

    [Fact]
    public void ABotOnATowerTopClimbsDownToAGoalAtTheLadderFoot()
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
            Vector3 stand = new(30050, 30020, 300), top = new(30040, 30010, 300), foot = new(30040, 30000, 0), goal = new(30033, 30000, 0);
            PathfindingProvider.SetPathfindingMgr(new LadderPathing(foot, top, endsAtFoot: true));
            bot.OnPositionUpdateFromPacket(stand);

            for (int tick = 0; tick < 200 && bot.movementComponent.PacketPosition.Z > 1; tick++)
            {
                TestWorld.Tick(50);
                if (bot.Brain.IsClimbing)
                    bot.Brain.Tick();
                else
                    bot.Brain.WalkTo(goal, 1, 50);
            }

            Assert.False(bot.Brain.IsClimbing);
            Assert.Equal(0, bot.movementComponent.PacketPosition.Z);
            Assert.True(Vector2.Distance(new(bot.X, bot.Y), new(goal.X, goal.Y)) < 10,
                $"stopped at {bot.movementComponent.PacketPosition}; {bot.Brain.LastPathInfo}");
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
    /// surface query would not, so only the link gets a bot up. With <paramref name="endsAtFoot"/>
    /// a path down ends on the Jump-flagged ground at the foot, as Detour returns it.
    /// </summary>
    private sealed class LadderPathing(Vector3 foot, Vector3 top, bool endsAtFoot = false) : PathfindingMgrBase
    {
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override bool HasLineOfSight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters) => true;
        public override Vector3? GetMoveAlongSurface(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters)
            => new Vector3(end.X, end.Y, start.Z);
        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end,
            EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes)
        {
            if (endsAtFoot && start.Z >= top.Z - 1 && end.Z < top.Z - 1)
            {
                nodes[0] = new(start, EDtPolyFlags.Walk);
                nodes[1] = new(top, EDtPolyFlags.Jump);
                nodes[2] = new(foot, EDtPolyFlags.Walk | EDtPolyFlags.Jump);
                nodes[3] = new(end, EDtPolyFlags.Walk | EDtPolyFlags.Jump);
                return new(PathfindingStatus.PathFound, 4);
            }
            if (endsAtFoot && start.Z < top.Z - 1)
            {
                nodes[0] = new(start, EDtPolyFlags.Walk | EDtPolyFlags.Jump);
                nodes[1] = new(end, EDtPolyFlags.Walk | EDtPolyFlags.Jump);
                return new(PathfindingStatus.PathFound, 2);
            }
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
