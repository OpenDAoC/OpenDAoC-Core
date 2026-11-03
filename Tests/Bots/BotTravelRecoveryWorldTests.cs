using System;
using System.Collections.Generic;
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
    [InlineData(BotActivity.TravellingToTown, false)]
    [InlineData(BotActivity.TravellingToSpot, false)]
    [InlineData(BotActivity.Wandering, false)]
    [InlineData(BotActivity.TravellingToTown, true)]
    [InlineData(BotActivity.TravellingToSpot, true)]
    public void StationaryTravelAbandonsTheDestinationWithoutTeleporting(BotActivity activity, bool boarding)
    {
        Region region = EnsureWorld();
        long previousTime = TestWorld.GameLoopTime;
        IPathfindingMgr previousPathing = PathfindingProvider.Instance;
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint)ePrivLevel.GM);
        BotParty party = null;
        try
        {
            TestWorld.SetGameLoopTime(1000);
            Assert.True(AutoBotManager.TrySpawn(gm, 3, eRealm.Albion, 15, null, out party, out string error), error);
            foreach (BotPlayer member in party.Members) EnterWorld(member);
            BotPlayer leader = party.Leader;
            party.Row.LevelAtLastTown = 10;
            party.SetActivity(activity, "test unreachable destination");
            Vector3 start = new(leader.X, leader.Y, leader.Z);
            HuntingSpot camp = new() { Region = region.ID, Center = start + new Vector3(5000, 0, 0) };
            typeof(BotParty).GetProperty(nameof(BotParty.Spot))!.SetValue(party, camp);
            if (boarding)
            {
                typeof(BotParty).GetField("_legs", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(party,
                    new List<TravelLeg> { new(TravelLegKind.Horse, new(region.ID, camp.Center), new(region.ID, camp.Center + new Vector3(5000, 0, 0)), "unreachable horse") });
                typeof(BotParty).GetField("_routed", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(party, true);
            }
            PathfindingProvider.SetPathfindingMgr(new NoTravelPath());
            MethodInfo walk = typeof(BotParty).GetMethod("Walk", BindingFlags.NonPublic | BindingFlags.Instance)!;
            for (int elapsed = 0; elapsed <= 60_000; elapsed += 500)
            {
                TestWorld.SetGameLoopTime(1000 + elapsed);
                walk.Invoke(party, [leader.Brain, leader, camp.Center, 100, 500L, TestWorld.GameLoopTime]);
            }
            Assert.Equal(boarding ? activity : BotActivity.ChoosingSpot, party.Planner.Activity);
            if (boarding)
                Assert.False((bool)typeof(BotParty).GetField("_routed", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(party)!);
            Assert.Equal(start, new Vector3(leader.X, leader.Y, leader.Z));
            Assert.Equal(10, party.Row.LevelAtLastTown);
            List<string> diagnostics = new();
            party.AppendDiagnostics(diagnostics, TestWorld.GameLoopTime);
            Assert.Contains(diagnostics, line => line.StartsWith($"Leader {leader.Name}:"));
            PartySnapshot snapshot = (PartySnapshot)typeof(BotParty).GetMethod("Snapshot", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(party, [leader, TestWorld.GameLoopTime])!;
            Assert.Equal(!boarding && activity == BotActivity.TravellingToTown, snapshot.TownVisitDeferred);
            if (!boarding && activity == BotActivity.TravellingToTown)
            {
                PartySnapshot retry = (PartySnapshot)typeof(BotParty).GetMethod("Snapshot", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(party, [leader, TestWorld.GameLoopTime + BotParty.TownRetryMilliseconds])!;
                Assert.False(retry.TownVisitDeferred);
            }
            if (!boarding && activity == BotActivity.TravellingToSpot)
            {
                Assert.True(party.CampDeferred(camp, TestWorld.GameLoopTime));
                Assert.False(party.CampDeferred(camp, TestWorld.GameLoopTime + BotParty.UnreachableCampRetryMilliseconds));
            }
        }
        finally
        {
            PathfindingProvider.SetPathfindingMgr(previousPathing);
            if (party != null) AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }

    [Fact]
    public void CampSelectionDoesNotImmediatelyChooseTheSameUnreachableCampAgain()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 40_000, privLevel: (uint)ePrivLevel.GM);
        List<GameNPC> mobs = new();
        BotParty party = null;
        try
        {
            byte blue = 1;
            while (HuntingSpots.ConOf(10, blue) != HuntingSpots.Blue) blue++;
            for (int i = 0; i < 5; i++) mobs.Add(AddMob(region, $"blocked camp rat {i}", blue, 40_000 + i * 40, 40_000));
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 10, eCharacterClass.Armsman, out party, out string error), error);
            EnterWorld(party.Leader);
            HuntingSpots.ClearCaches();
            MethodInfo choose = typeof(BotParty).GetMethod("ChooseSpot", BindingFlags.NonPublic | BindingFlags.Instance)!;
            choose.Invoke(party, [party.Leader]);
            HuntingSpot camp = Assert.IsType<HuntingSpot>(party.Spot);
            party.SetActivity(BotActivity.TravellingToSpot, "test camp");
            party.SetActivity(BotActivity.ChoosingSpot, "camp out of reach");
            choose.Invoke(party, [party.Leader]);
            Assert.Null(party.Spot); // Even the final shared/unsafe fallback must exclude it.
            Assert.True(party.CampDeferred(camp, TestWorld.GameLoopTime));
        }
        finally
        {
            foreach (GameNPC mob in mobs) mob.Delete();
            if (party != null) AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
            HuntingSpots.ClearCaches();
        }
    }

    [Theory]
    [InlineData("gave up walking home")]
    [InlineData("restored")]
    public void TownErrandsResumeTravelWhenThePartyNeverReachedTown(string reason)
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint)ePrivLevel.GM);
        BotParty party = null;
        try
        {
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 15, eCharacterClass.Armsman, out party, out string error), error);
            EnterWorld(party.Leader);
            party.EconomyEnabled = false;
            party.Row.TownX = party.Leader.X + 20_000;
            party.Row.LevelAtLastTown = 10;
            party.SetActivity(BotActivity.InTown, reason);
            typeof(BotParty).GetMethod("DoTownErrands", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(party, [party.Leader.Brain, party.Leader, 500L, TestWorld.GameLoopTime]);
            Assert.Equal(BotActivity.TravellingToTown, party.Planner.Activity);
            Assert.Equal(10, party.Row.LevelAtLastTown);
        }
        finally
        {
            if (party != null) AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
        }
    }

    private sealed class NoTravelPath : PathfindingMgrBase
    {
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end,
            EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes) => new(PathfindingStatus.NoPathFound, 0);
    }
}
