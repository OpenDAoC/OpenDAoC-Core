using System;
using System.Reflection;
using DOL.AI.Brain;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    private sealed class RetaliationWorld : IDisposable
    {
        public readonly Region Region;
        public readonly GamePlayer Observer;
        public readonly GamePlayer Enemy;
        public readonly BotParty Party;

        public RetaliationWorld(int size = 3)
        {
            Region = EnsureWorld();
            Observer = CreateQuestObserver(Region);
            Enemy = CreateQuestObserver(Region);
            Enemy.Client.Account.PrivLevel = (uint)ePrivLevel.Player;
            Enemy.Client.Account.Realm = (int)eRealm.Midgard;
            Enemy.Realm = eRealm.Midgard;
            Enemy.X += 100;
            Assert.True(AutoBotManager.TrySpawn(Observer, size, eRealm.Albion, 5, eCharacterClass.Armsman, out Party, out string message), message);
            Party.Paused = true;
            Party.QuestsEnabled = false;
            Party.EconomyEnabled = false;
            foreach (BotPlayer bot in Party.Members) EnterWorld(bot);
            Assert.True(GameServer.ServerRules.IsAllowedToAttack(Party.Leader, Enemy, true), "test enemy must be attackable under normal rules");
        }

        public static AttackData Attack(GameLiving attacker, BotPlayer victim, eAttackResult result = eAttackResult.Missed) => new()
        {
            Attacker = attacker, Target = victim, AttackType = AttackData.eAttackType.MeleeOneHand, AttackResult = result
        };

        public void Dispose()
        {
            AutoBotManager.Delete(Party);
            RemoveObserver(Enemy);
            RemoveObserver(Observer);
        }

        public static void RemoveObserver(GamePlayer player)
        {
            ClientService.Instance.OnClientDisconnect(player.Client);
            player.Client.SessionId.Dispose();
            TestWorld.RemovePlayer(player);
        }
    }

    [Fact]
    public void AttackOnOneFollowerMakesTheWholePartyPrioritiseThePlayerOverItsMob()
    {
        using var world = new RetaliationWorld(8);
        GameNPC mob = AddMob(world.Region, "retaliation test prey", 5, 30_100, 30_000);
        FieldInfo target = typeof(BotBrain).GetField("_target", BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (BotPlayer bot in world.Party.Members)
        {
            target.SetValue(bot.Brain, mob);
            Assert.Same(mob, bot.Brain.PickTarget(world.Party.Leader));
        }
        BotPlayer victim = world.Party.Members[7];
        victim.OnAttackedByEnemy(RetaliationWorld.Attack(world.Enemy, victim));
        foreach (BotPlayer bot in world.Party.Members)
        {
            Assert.Same(world.Enemy, bot.Brain.PickTarget(world.Party.Leader));
            bot.Stance = BotStance.Passive;
            Assert.Same(world.Enemy, bot.Brain.PickTarget(world.Party.Leader));
        }
        Assert.Equal(1, world.Party.CountPlayerAggressorsNear(victim, world.Enemy, 350, countCenter: true));
        mob.Delete();
    }

    [Fact]
    public void RetaliationStartsActualCombatForEveryGroupMember()
    {
        using var world = new RetaliationWorld();
        foreach (BotPlayer bot in world.Party.Members) bot.Role = BotRole.Melee;
        BotPlayer victim = world.Party.Members[1];
        victim.OnAttackedByEnemy(RetaliationWorld.Attack(world.Enemy, victim));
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

    [Fact]
    public void RetaliationOnlyStartsForAnActualEnemyAttackIncludingPlayerPets()
    {
        using var world = new RetaliationWorld();
        BotPlayer victim = world.Party.Members[1];
        Assert.Null(world.Party.PlayerRetaliationTarget(victim)); // Nearby players are not proactive targets.
        victim.OnAttackedByEnemy(RetaliationWorld.Attack(world.Enemy, victim, eAttackResult.NotAllowed_ServerRules));
        Assert.Null(world.Party.PlayerRetaliationTarget(victim));
        AttackData harmless = RetaliationWorld.Attack(world.Enemy, victim);
        harmless.CausesCombat = false;
        world.Party.RecordPlayerAttack(victim, harmless);
        Assert.Null(world.Party.PlayerRetaliationTarget(victim));
        world.Enemy.Realm = victim.Realm;
        world.Party.RecordPlayerAttack(victim, RetaliationWorld.Attack(world.Enemy, victim));
        Assert.Null(world.Party.PlayerRetaliationTarget(victim));
        world.Enemy.Realm = eRealm.Midgard;
        GameNPC pet = new() { Name = "retaliation test pet", Realm = eRealm.Midgard };
        pet.SetOwnBrain(new ControlledMobBrain(world.Enemy));
        victim.OnAttackedByEnemy(RetaliationWorld.Attack(pet, victim));
        foreach (BotPlayer bot in world.Party.Members)
            Assert.Same(world.Enemy, bot.Brain.PickTarget(world.Party.Leader));
    }

    [Fact]
    public void RetaliationFocusStaysSharedThenChangesWhenTheFirstEnemyDies()
    {
        using var world = new RetaliationWorld();
        GamePlayer second = CreateQuestObserver(world.Region);
        second.Client.Account.PrivLevel = (uint)ePrivLevel.Player;
        second.Realm = eRealm.Midgard;
        try
        {
            BotPlayer victim = world.Party.Members[1];
            world.Party.RecordPlayerAttack(victim, RetaliationWorld.Attack(world.Enemy, victim));
            Assert.Same(world.Enemy, world.Party.PlayerRetaliationTarget(victim));
            System.Threading.Tasks.Parallel.For(0, 256, index =>
            {
                BotPlayer attacked = world.Party.Members[index % world.Party.Members.Count];
                world.Party.RecordPlayerAttack(attacked, RetaliationWorld.Attack(index % 2 == 0 ? world.Enemy : second, attacked));
            });
            foreach (BotPlayer bot in world.Party.Members)
                Assert.Same(world.Enemy, bot.Brain.PickTarget(world.Party.Leader));
            world.Enemy.Health = 0;
            foreach (BotPlayer bot in world.Party.Members)
                Assert.Same(second, bot.Brain.PickTarget(world.Party.Leader));
            second.Client.Account.PrivLevel = (uint)ePrivLevel.GM; // Normal GM protection must still apply.
            Assert.Null(world.Party.PlayerRetaliationTarget(victim));
        }
        finally { RetaliationWorld.RemoveObserver(second); }
    }

    [Fact]
    public void RetaliationAssistsAFarFollowerButDropsUnreachableOrExpiredEnemies()
    {
        using var world = new RetaliationWorld();
        BotPlayer victim = world.Party.Members[1];
        victim.X = 33_500;
        world.Enemy.X = 36_000;
        world.Party.RecordPlayerAttack(victim, RetaliationWorld.Attack(world.Enemy, victim));
        Assert.Same(world.Enemy, world.Party.Leader.Brain.PickTarget(world.Party.Leader));
        world.Enemy.X = 60_000;
        Assert.Null(world.Party.PlayerRetaliationTarget(victim));
        world.Enemy.X = 30_100;
        world.Party.RecordPlayerAttack(victim, RetaliationWorld.Attack(world.Enemy, victim));
        Assert.Same(world.Enemy, world.Party.PlayerRetaliationTarget(victim));
        TestWorld.Tick(BotParty.PlayerRetaliationMemoryMilliseconds + 1);
        Assert.Null(world.Party.PlayerRetaliationTarget(victim));
        Assert.Null(world.Party.QuestTarget(victim));
    }
}
