using System;
using System.Numerics;
using DOL.AI.Brain;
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
    public void RealmObjectiveTravelWalksAroundAnAggressiveCamp(bool preferredSideBlocked)
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint)ePrivLevel.GM);
        GameNPC camp = AddMob(region, "objective road camp", 60, 31_500, 30_000);
        ((StandardMobBrain)camp.Brain).AggroLevel = 100;
        ((StandardMobBrain)camp.Brain).AggroRange = 600;
        GameNPC dragon = AddMob(region, "detour objective dragon", 50, 40_000, 30_000);
        IPathfindingMgr previous = PathfindingProvider.Instance;
        BotParty party = null;
        try
        {
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 40, eCharacterClass.Armsman, out party, out string error), error);
            BotPlayer bot = party.Members[0]; EnterWorld(bot);
            PathfindingProvider.SetPathfindingMgr(new FlatObjectiveTravelPathing(preferredSideBlocked));
            gm.MoveTo(region.ID, 34_500, 30_000, 0, 0); gm.TargetObject = dragon;
            Assert.True(AutoBotObjectives.TrySet(gm, eRealm.Albion, false, out error), error);
            AutoBotObjectives.Tick();
            AutoBotObjective objective = AutoBotObjectives.For(bot);
            float closest = float.MaxValue;
            for (int tick = 0; tick < 1800 && !objective.AtRally(bot); tick++)
            {
                TestWorld.Tick(50); BotService.Instance.Tick();
                closest = Math.Min(closest, Distance2D(bot, new Vector3(camp.X, camp.Y, camp.Z)));
            }
            Assert.True(objective.AtRally(bot), bot.Brain.LastPathInfo);
            Assert.True(closest >= 600, $"The rally route crossed the camp's aggro range: {closest}");
        }
        finally
        {
            AutoBotObjectives.Clear(eRealm.Albion); AutoBotObjectives.Tick();
            PathfindingProvider.SetPathfindingMgr(previous);
            if (party != null) AutoBotManager.Delete(party);
            camp.Delete(); dragon.Delete(); gm.Delete();
        }
    }

    private sealed class FlatObjectiveTravelPathing(bool preferredSideBlocked) : PathfindingMgrBase
    {
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override bool TrySnapToMesh(Zone zone, ref Vector3 position, float range) => !preferredSideBlocked || position.Y <= 30_050;
        public override Vector3? GetFloorBeneath(Zone zone, Vector3 position, float depth, EDtPolyFlags[] filters) => new Vector3(position.X, position.Y, 0);
        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes)
        {
            nodes[0] = new(start, EDtPolyFlags.Walk); nodes[1] = new(end, EDtPolyFlags.Walk);
            return new(PathfindingStatus.PathFound, 2);
        }
    }
}
