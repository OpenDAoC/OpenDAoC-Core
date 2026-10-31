using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;
using DOL.GS.ServerRules;
using DOL.GS.Tests.Integration;
using static DOL.GS.ServerRules.IServerRules;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Theory]
    [InlineData("autonomous", true)]
    [InlineData("recent", false)]
    [InlineData("grey", false)]
    [InlineData("other-fake", false)]
    public void AutonomousBotKillsPayRealmPointsThroughNormalRewardProcessing(string scenario, bool paysRp)
    {
        using var world = new RetaliationWorld(1);
        BotPlayer victim = world.Party.Leader;
        GamePlayer killer = world.Enemy;
        FieldInfo managerField = typeof(GameServer).GetField("m_keepManager", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object oldManager = managerField.GetValue(GameServer.Instance);
        int oldWorth = Properties.RP_WORTH_SECONDS;
        double oldRate = Properties.RP_RATE;
        bool oldZoneBonuses = Properties.ENABLE_ZONE_BONUSES;
        BotParty originalParty = victim.Party;
        managerField.SetValue(GameServer.Instance, new DefaultKeepManager());
        try
        {
            Properties.RP_WORTH_SECONDS = 300;
            Properties.RP_RATE = 1;
            Properties.ENABLE_ZONE_BONUSES = false;
            killer.GainRP = true;
            victim.DBCharacter.Level = scenario == "grey" ? 1 : 50;
            victim.DBCharacter.PlayedTime = 86_400;
            victim.DBCharacter.LastPlayed = DateTime.Now;
            victim.DeathTime = scenario == "recent" ? victim.PlayedTime : 0;
            if (scenario == "other-fake") victim.Party = null;
            var stats = new EntityCountTotalDamagePair(1, 100, killer.Level);
            var players = new Dictionary<GamePlayer, EntityCountTotalDamagePair> { [killer] = stats };
            var groups = new Dictionary<Group, EntityCountTotalDamagePair>();
            long rpBefore = killer.RealmPoints;
            long bpBefore = killer.BountyPoints;
            long xpBefore = killer.Experience;
            PlayerKillRewardProcessor processor = new(killer, killer, victim, stats, 100, groups, players, 0);
            processor.ProcessRewards(out _, out int earned);
            Assert.Equal(paysRp, earned > 0);
            Assert.Equal(paysRp, killer.RealmPoints > rpBefore);
            Assert.Equal(bpBefore, killer.BountyPoints);
            Assert.Equal(xpBefore, killer.Experience);
        }
        finally
        {
            victim.Party = originalParty;
            Properties.RP_WORTH_SECONDS = oldWorth;
            Properties.RP_RATE = oldRate;
            Properties.ENABLE_ZONE_BONUSES = oldZoneBonuses;
            managerField.SetValue(GameServer.Instance, oldManager);
        }
    }

    [Fact]
    public void GroupSightDoesNotLetOtherBotsTargetOrCountAPlayerTheyCannotDetect()
    {
        using var world = new RetaliationWorld();
        PlaceNearbyEnemyWorld(world, 30_100);
        BotPlayer near = world.Party.Members[1];
        BotPlayer far = world.Party.Members[0];
        far.OnPositionUpdateFromPacket(new Vector3(31_000, 30_000, 0));
        world.Enemy.Stealth(true);
        TestWorld.Tick(50);
        Assert.True(world.Enemy.IsStealthed);
        Assert.True(near.CanDetect(world.Enemy));
        Assert.False(far.CanDetect(world.Enemy));
        world.Party.RecordPlayerAttack(near, RetaliationWorld.Attack(world.Enemy, near));
        Assert.Same(world.Enemy, world.Party.PlayerRetaliationTarget(near));
        Assert.Null(world.Party.PlayerRetaliationTarget(far));
        typeof(BotBrain).GetField("_target", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(far.Brain, world.Enemy);
        near.TargetObject = world.Enemy;
        near.LastAttackTickPvP = TestWorld.GameLoopTime;
        Assert.Null(far.Brain.PickTarget(near)); // Neither its cached target nor owner assist may leak sight.
        Assert.Equal(1, world.Party.CountPlayerAggressorsNear(near, world.Enemy, 3500, true));
        Assert.Equal(0, world.Party.CountPlayerAggressorsNear(far, world.Enemy, 3500, true));
    }

    [Fact]
    public void BotsDropPreviouslyVisibleTargetsAndStopAttackingWhenTheyBecomeUndetectable()
    {
        using var world = new RetaliationWorld();
        PlaceNearbyEnemyWorld(world, 30_100);
        BotPlayer near = world.Party.Members[1];
        BotPlayer far = world.Party.Members[0];
        far.OnPositionUpdateFromPacket(new Vector3(31_000, 30_000, 0));
        world.Party.RecordPlayerAttack(near, RetaliationWorld.Attack(world.Enemy, near));
        Assert.Same(world.Enemy, world.Party.PlayerRetaliationTarget(far));
        typeof(BotBrain).GetField("_target", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(far.Brain, world.Enemy);
        far.TargetObject = world.Enemy;
        world.Enemy.Stealth(true);
        TestWorld.Tick(500);
        Assert.True(world.Enemy.IsStealthed);
        far.attackComponent.AttackState = true;
        far.Brain.Tick();
        Assert.False(far.attackComponent.AttackState);
        Assert.NotSame(world.Enemy, far.TargetObject);
        Assert.Null(far.Brain.PickTarget(near));
        Assert.Same(world.Enemy, world.Party.PlayerRetaliationTarget(near)); // Legitimate close detection remains.
        world.Enemy.Stealth(false);
        TestWorld.Tick(0);
        Assert.Same(world.Enemy, world.Party.PlayerRetaliationTarget(far));
    }
}
