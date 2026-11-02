using System.Numerics;
using System.Reflection;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void RealmObjectiveRecoveryWaitsForNearbyCombatInsteadOfADistantRaid(bool objectiveActive, bool nearby, bool shouldRevive)
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint)ePrivLevel.GM);
        GameNPC dragon = AddMob(region, "recovery dragon", 50, 35_000, 30_000);
        BotParty party = null;
        try
        {
            Assert.True(AutoBotManager.TrySpawn(gm, 2, eRealm.Albion, 40, null, out party, out string error), error);
            foreach (BotPlayer bot in party.Members) EnterWorld(bot);
            BotPlayer active = party.Members[0], fallen = party.Members[1];
            active.MoveTo(region.ID, nearby ? 30_500 : 50_000, 30_000, gm.Z, 0);
            if (objectiveActive) fallen.Brain.SetRealmObjective(new AutoBotObjective(eRealm.Albion, new WorldPoint(region.ID, new Vector3(gm.X, gm.Y, gm.Z)), dragon, null));
            TestWorld.Tick(1);
            fallen.Die(dragon);
            TestWorld.Tick(16_000);
            active.LastAttackTickPvE = GameLoop.GameLoopTime;
            typeof(BotBrain).GetField("_nextThink", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(fallen.Brain, 0L);
            fallen.Brain.Tick();
            Assert.Equal(shouldRevive, fallen.IsAlive);
            if (shouldRevive) Assert.InRange(Distance2D(fallen, new Vector3(30_000, 30_000, gm.Z)), 0, 5000);
        }
        finally
        {
            if (party != null) AutoBotManager.Delete(party);
            dragon.Delete(); gm.Delete();
        }
    }

    [Fact]
    public void ADeadObjectivePartyRecoversEachMemberAtItsOwnLocation()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint)ePrivLevel.GM);
        GameNPC dragon = AddMob(region, "split recovery dragon", 50, 35_000, 30_000);
        BotParty party = null;
        try
        {
            Assert.True(AutoBotManager.TrySpawn(gm, 2, eRealm.Albion, 40, null, out party, out string error), error);
            foreach (BotPlayer bot in party.Members) EnterWorld(bot);
            BotPlayer first = party.Members[0], second = party.Members[1];
            second.MoveTo(region.ID, 50_000, 30_000, gm.Z, 0);
            var objective = new AutoBotObjective(eRealm.Albion, new WorldPoint(region.ID, new Vector3(gm.X, gm.Y, gm.Z)), dragon, null);
            first.Brain.SetRealmObjective(objective); second.Brain.SetRealmObjective(objective);
            TestWorld.Tick(1); first.Die(dragon); second.Die(dragon); TestWorld.Tick(16_000);
            foreach (BotPlayer bot in party.Members)
            {
                typeof(BotBrain).GetField("_nextThink", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(bot.Brain, 0L);
                bot.Brain.Tick();
                Assert.True(bot.IsAlive);
            }
            Assert.InRange(Distance2D(first, new Vector3(30_000, 30_000, gm.Z)), 0, 5000);
            Assert.InRange(Distance2D(second, new Vector3(50_000, 30_000, gm.Z)), 0, 5000);
        }
        finally
        {
            if (party != null) AutoBotManager.Delete(party);
            dragon.Delete(); gm.Delete();
        }
    }

    [Fact]
    public void RealmObjectiveLateArrivalsKeepRallyingAfterQuorumAndRejoinAfterDeath()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        GameNPC dragon = AddMob(region, "late arrival dragon", 50, 35_000, 30_000);
        BotParty party = null;
        try
        {
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 40, null, out party, out string error), error);
            BotPlayer bot = party.Members[0];
            EnterWorld(bot);
            bot.MoveTo(region.ID, 27_000, 30_000, gm.Z, 0);
            gm.TargetObject = dragon;
            Assert.True(AutoBotObjectives.TrySet(gm, eRealm.Albion, false, out string message), message);
            AutoBotObjectives.Tick();
            AutoBotObjective objective = AutoBotObjectives.For(bot);
            objective.Phase = BotObjectivePhase.Attacking; // The rest of the raid has already reached quorum.
            Assert.Null(objective.NextTarget(bot));
            Assert.False(bot.Brain.HasVisitedRealmRally);

            bot.MoveTo(region.ID, gm.X, gm.Y, gm.Z, 0);
            Assert.Same(dragon, objective.NextTarget(bot));
            Assert.True(bot.Brain.HasVisitedRealmRally);
            bot.OnPositionUpdateFromPacket(new Vector3(34_000, 30_000, gm.Z));
            Assert.Same(dragon, objective.NextTarget(bot)); // Normal walking toward the raid does not undo arrival.

            bot.Brain.OnDied();
            Assert.Null(objective.NextTarget(bot));
            Assert.True(bot.Brain.HasVisitedRealmRally); // Arrival history survives a death; raid readiness does not.
            bot.Brain.SetRealmObjective(null);
            Assert.False(bot.Brain.HasVisitedRealmRally);
        }
        finally
        {
            AutoBotObjectives.Clear(eRealm.Albion);
            AutoBotObjectives.Tick();
            if (party != null) AutoBotManager.Delete(party);
            dragon.Delete();
            gm.Delete();
        }
    }
}
