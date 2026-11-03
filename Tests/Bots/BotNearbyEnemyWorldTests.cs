using System;
using System.Reflection;
using System.Numerics;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    private static void PlaceNearbyEnemyWorld(RetaliationWorld world, int enemyX)
    {
        foreach (BotPlayer bot in world.Party.Members)
            bot.OnPositionUpdateFromPacket(new Vector3(30_000, 30_000, 0));
        world.Enemy.OnPositionUpdateFromPacket(new Vector3(enemyX, 30_000, 0));
    }

    [Fact]
    public void NearbyEnemyScanHonoursExactThreeThousandUnitBoundaryAndSharedScanInterval()
    {
        using var world = new RetaliationWorld();
        PlaceNearbyEnemyWorld(world, 33_001);
        world.Party.Paused = false;
        Assert.Null(world.Party.PlayerRetaliationTarget(world.Party.Leader));
        world.Enemy.OnPositionUpdateFromPacket(new Vector3(33_000, 30_000, 0));
        foreach (BotPlayer bot in world.Party.Members)
            Assert.Null(world.Party.PlayerRetaliationTarget(bot)); // All members share the scan cooldown.
        TestWorld.Tick(BotParty.PlayerEnemyScanMilliseconds);
        foreach (BotPlayer bot in world.Party.Members)
            Assert.Same(world.Enemy, bot.Brain.PickTarget(world.Party.Leader));
    }

    [Fact]
    public void NearbyEnemySeenByAFollowerBecomesTheWholePartysPriorityOverItsMob()
    {
        using var world = new RetaliationWorld(8);
        PlaceNearbyEnemyWorld(world, 39_000);
        world.Party.Members[7].OnPositionUpdateFromPacket(new Vector3(36_000, 30_000, 0));
        GameNPC mob = AddMob(world.Region, "nearby player test prey", 5, 30_100, 30_000);
        FieldInfo target = typeof(BotBrain).GetField("_target", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (BotPlayer bot in world.Party.Members) target.SetValue(bot.Brain, mob);
        world.Party.Paused = false;
        foreach (BotPlayer bot in world.Party.Members)
            Assert.Same(world.Enemy, bot.Brain.PickTarget(world.Party.Leader));
        mob.Delete();
    }

    [Theory]
    [InlineData("friendly")]
    [InlineData("protected")]
    [InlineData("dead")]
    [InlineData("stealth")]
    public void NearbyEnemyScanRejectsPlayersThatAreNotVisibleAttackableEnemies(string condition)
    {
        using var world = new RetaliationWorld();
        PlaceNearbyEnemyWorld(world, 33_000);
        switch (condition)
        {
            case "friendly": world.Enemy.Realm = eRealm.Albion; break;
            case "protected": world.Enemy.Client.Account.PrivLevel = (uint)ePrivLevel.GM; break;
            case "dead": world.Enemy.Health = 0; break;
            case "stealth":
                world.Enemy.Stealth(true);
                TestWorld.Tick(0);
                Assert.True(world.Enemy.IsStealthed);
                Assert.False(world.Party.Leader.CanDetect(world.Enemy));
                break;
        }
        world.Party.Paused = false;
        foreach (BotPlayer bot in world.Party.Members)
            Assert.Null(world.Party.PlayerRetaliationTarget(bot));
    }

    [Fact]
    public void NearbyEnemyScanKeepsTheNearestSharedFocusUntilItDies()
    {
        using var world = new RetaliationWorld();
        PlaceNearbyEnemyWorld(world, 32_000);
        GamePlayer nearer = CreateQuestObserver(world.Region);
        nearer.Client.Account.PrivLevel = (uint)ePrivLevel.Player;
        nearer.Realm = eRealm.Midgard;
        nearer.OnPositionUpdateFromPacket(new Vector3(31_000, 30_000, 0));
        try
        {
            world.Party.Paused = false;
            foreach (BotPlayer bot in world.Party.Members)
                Assert.Same(nearer, bot.Brain.PickTarget(world.Party.Leader));
            world.Enemy.OnPositionUpdateFromPacket(new Vector3(30_100, 30_000, 0));
            TestWorld.Tick(BotParty.PlayerEnemyScanMilliseconds);
            Assert.Same(nearer, world.Party.PlayerRetaliationTarget(world.Party.Leader));
            nearer.Health = 0;
            TestWorld.Tick(BotParty.PlayerEnemyScanMilliseconds);
            foreach (BotPlayer bot in world.Party.Members)
                Assert.Same(world.Enemy, bot.Brain.PickTarget(world.Party.Leader));
        }
        finally { RetaliationWorld.RemoveObserver(nearer); }
    }

    [Fact]
    public void NearbyEnemyScanDoesNotStartNewFightsWhilePausedOrAllMembersArePassive()
    {
        using var world = new RetaliationWorld();
        PlaceNearbyEnemyWorld(world, 30_100);
        Assert.Null(world.Party.PlayerRetaliationTarget(world.Party.Leader));
        foreach (BotPlayer bot in world.Party.Members) bot.Stance = BotStance.Passive;
        world.Party.Paused = false;
        Assert.Null(world.Party.PlayerRetaliationTarget(world.Party.Leader));
        world.Party.Members[1].Stance = BotStance.Follow;
        TestWorld.Tick(BotParty.PlayerEnemyScanMilliseconds);
        Assert.Same(world.Enemy, world.Party.PlayerRetaliationTarget(world.Party.Leader));
    }

    [Fact]
    public void NearbyEnemyStartsActualCombatAcrossTheGroupWithoutAttackingFirst()
    {
        using var world = new RetaliationWorld();
        PlaceNearbyEnemyWorld(world, 30_100);
        foreach (BotPlayer bot in world.Party.Members) bot.Role = BotRole.Melee;
        world.Party.Paused = false;
        int attacked = 0;
        int all = (1 << world.Party.Members.Count) - 1;
        for (int step = 0; step < 100 && attacked != all; step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
            for (int index = 0; index < world.Party.Members.Count; index++)
            {
                BotPlayer bot = world.Party.Members[index];
                if (bot.TargetObject == world.Enemy && bot.attackComponent.AttackState)
                    attacked |= 1 << index;
            }
        }
        Assert.Equal(all, attacked);
        foreach (BotPlayer bot in world.Party.Members) Assert.True(string.IsNullOrEmpty(bot.Brain.LastError), bot.Brain.LastError);
    }
}
