using System.Numerics;
using Blackthorn.GameLab;
using DOL.AI.Brain;
using DOL.GS;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
public sealed class NpcFollowNavmeshGameLabTests
{
    private const int TargetX = 10_000;
    private const int TargetY = 10_000;
    private const int TargetZ = 4; // Slightly above the fake mesh, like a client position.

    [Fact]
    public void Npc_within_follow_distance_of_its_target_does_not_query_the_navmesh()
    {
        using GameLabWorld game = GameLabWorld.Start();
        using FollowScenario scenario = FollowScenario.Create(game, npcDistance: 10);

        game.AdvanceBy(TimeSpan.FromSeconds(2));

        Assert.Equal(0, scenario.Mesh.Snaps);
        Assert.Same(scenario.Target.Value, scenario.Npc.movementComponent.FollowTarget);
    }

    [Fact]
    public void Npc_chasing_a_stationary_target_snaps_once_until_the_navmesh_changes()
    {
        using GameLabWorld game = GameLabWorld.Start();
        using FollowScenario scenario = FollowScenario.Create(game, npcDistance: 600);

        game.AdvanceBy(TimeSpan.FromSeconds(1));

        Assert.Equal(1, scenario.Mesh.Snaps);
        Assert.Equal(new Vector3(TargetX, TargetY, 0), scenario.Npc.movementComponent.Destination);

        scenario.Mesh.Revision++;
        game.AdvanceBy(TimeSpan.FromMilliseconds(150));

        Assert.Equal(2, scenario.Mesh.Snaps);
    }

    [Fact]
    public void Small_target_moves_reuse_a_vertical_snap_and_larger_moves_snap_again()
    {
        using GameLabWorld game = GameLabWorld.Start();
        using FollowScenario scenario = FollowScenario.Create(game, npcDistance: 1200);

        game.AdvanceBy(TimeSpan.FromMilliseconds(150));
        Assert.Equal(1, scenario.Mesh.Snaps);

        scenario.Target.Value.OnPositionUpdateFromPacket(new Vector3(TargetX + 5, TargetY, TargetZ));
        game.AdvanceBy(TimeSpan.FromMilliseconds(150));

        Assert.Equal(1, scenario.Mesh.Snaps);
        Assert.Equal(new Vector3(TargetX + 5, TargetY, 0), scenario.Npc.movementComponent.Destination);

        scenario.Target.Value.OnPositionUpdateFromPacket(new Vector3(TargetX + 100, TargetY, TargetZ));
        game.AdvanceBy(TimeSpan.FromMilliseconds(150));

        Assert.Equal(2, scenario.Mesh.Snaps);
        Assert.Equal(new Vector3(TargetX + 100, TargetY, 0), scenario.Npc.movementComponent.Destination);
    }

    private sealed class FollowScenario : IDisposable
    {
        private readonly IPathfindingMgr _previousMgr;
        private readonly Zone _zone;

        private FollowScenario(GameLabPlayer target, GameNPC npc, FlatMesh mesh, Zone zone, IPathfindingMgr previousMgr)
        {
            Target = target;
            Npc = npc;
            Mesh = mesh;
            _zone = zone;
            _previousMgr = previousMgr;
        }

        public GameLabPlayer Target { get; }
        public GameNPC Npc { get; }
        public FlatMesh Mesh { get; }

        public static FollowScenario Create(GameLabWorld game, int npcDistance)
        {
            GameLabPlayer target = game.SpawnPlayer(new GameLabPlayerSpec("Followed", eRealm.Albion, 50,
                new GameLabPosition(1, TargetX, TargetY, TargetZ, 0)));
            GameLabNpc npc = game.SpawnNpc(() => new GameNPC(), "Follower", target);
            GameNPC body = npc.Value;
            body.Realm = eRealm.None;
            body.MaxSpeedBase = 191;

            if (body.Brain is StandardMobBrain brain)
            {
                brain.AggroLevel = 0;
                brain.AggroRange = 0;
            }

            game.Place(npc, new GameLabPosition(1, TargetX - npcDistance, TargetY, 0, 0));
            body.movementComponent.ForceUpdatePosition();

            Zone zone = target.Value.CurrentZone;
            FlatMesh mesh = new();
            IPathfindingMgr previousMgr = PathfindingProvider.Instance;
            PathfindingProvider.SetPathfindingMgr(mesh);
            zone.IsPathfindingEnabled = true;
            body.Follow(target.Value, body.StickMinimumRange, body.StickMaximumRange);
            return new FollowScenario(target, body, mesh, zone, previousMgr);
        }

        public void Dispose()
        {
            _zone.IsPathfindingEnabled = false;
            PathfindingProvider.SetPathfindingMgr(_previousMgr);
        }
    }

    // A flat navmesh at Z = 0 everywhere. Paths are unavailable, so followers walk straight to the snapped destination.
    private sealed class FlatMesh : PathfindingMgrBase
    {
        public int Snaps;
        public long Revision;

        public override bool IsAvailable => true;

        public override long GetNavigationRevision(Zone zone) => Revision;

        public override bool TrySnapToMesh(Zone zone, ref Vector3 position, float range)
        {
            Snaps++;
            position = position with { Z = 0 };
            return true;
        }
    }
}
