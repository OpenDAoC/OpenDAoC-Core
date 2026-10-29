using Blackthorn.GameLab;
using Blackthorn.GS.NpcDirector;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

/// <summary>
/// A mob that a player tags and a non-player NPC (town guard, merchant) finishes must not give
/// quest/XP credit, but bonedancer armies and other pets must keep counting as player damage.
/// </summary>
[Collection("game-server")]
public sealed class NpcDamageKillCreditTests
{
    [Fact]
    public void Town_npc_damage_voids_rewards()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer("Tagger");
        GameNPC mob = SpawnMob(game, player);
        GameNPC townGuard = game.SpawnNpc(() => new GameNPC(), "Dvalin Guard", near: player).Value;
        GameNPC merchant = game.SpawnNpc(() => new GameMerchant(), "Merchant", near: player).Value;

        mob.TakeDamage(player.Value, eDamageType.Slash, 10, 0);
        Assert.Equal(GameNPC.RewardEligibility.Eligible, mob.RewardStatus);

        mob.TakeDamage(townGuard, eDamageType.Slash, 10, 0);
        Assert.True(mob.WasDamagedByGuardian);
        Assert.Equal(GameNPC.RewardEligibility.DeniedGuardDamaged, mob.RewardStatus);

        GameNPC mob2 = SpawnMob(game, player);
        mob2.TakeDamage(player.Value, eDamageType.Slash, 10, 0);
        mob2.TakeDamage(merchant, eDamageType.Slash, 10, 0);
        Assert.Equal(GameNPC.RewardEligibility.DeniedGuardDamaged, mob2.RewardStatus);
    }

    [Fact]
    public void Bonedancer_army_damage_keeps_rewards()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer("Bonedancer");
        (GameSummonedPet commander, BdMeleeSubPet minion) = SpawnArmy(game, player);
        GameNPC mob = SpawnMob(game, player);

        mob.TakeDamage(commander, eDamageType.Crush, 10, 0);
        mob.TakeDamage(minion, eDamageType.Crush, 10, 0);

        Assert.False(mob.WasDamagedByGuardian);
        Assert.Equal(GameNPC.RewardEligibility.Eligible, mob.RewardStatus);
    }

    [Fact]
    public void Bonedancer_minion_with_broken_owner_chain_keeps_rewards()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer("Bonedancer");
        (GameSummonedPet commander, BdMeleeSubPet minion) = SpawnArmy(game, player);
        GameNPC mob = SpawnMob(game, player);

        // Commander mid-release: its brain is no longer controlled, so the minion's damage is
        // recorded against the commander NPC itself instead of the player.
        commander.SetOwnBrain(new StandardMobBrain());
        mob.TakeDamage(minion, eDamageType.Crush, 10, 0);
        Assert.Contains(mob.XPGainers.Keys, key => key == commander);

        Assert.False(mob.WasDamagedByGuardian);
        Assert.Equal(GameNPC.RewardEligibility.Eligible, mob.RewardStatus);
    }

    [Fact]
    public void Player_and_controlled_pet_can_attack_a_protected_quest_npc()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer("Necromancer");
        GameNPC assassin = game.SpawnNpc(() => new GameNPC(), "Arawnite Assassin", near: player).Value;
        assassin.Realm = eRealm.None;
        assassin.TempProperties.SetProperty(NpcDirectorRegistry.ProtectFromNpcAttacksProperty, true);

        GameNPC pet = game.SpawnNpc(
            () => new GameSummonedPet(new NpcTemplate()),
            "Necromancer's pet",
            near: player).Value;
        pet.SetOwnBrain(new ControlledMobBrain(player.Value));

        Assert.True(DOL.GS.GameServer.ServerRules.IsAllowedToAttack(player.Value, assassin, true));
        Assert.True(DOL.GS.GameServer.ServerRules.IsAllowedToAttack(pet, assassin, true));

        GameNPC unrelatedNpc = game.SpawnNpc(() => new GameNPC(), "Unrelated NPC", near: player).Value;
        unrelatedNpc.Realm = eRealm.None;
        Assert.False(DOL.GS.GameServer.ServerRules.IsAllowedToAttack(unrelatedNpc, assassin, true));
    }

    [Fact]
    public void Guard_finished_mob_gives_no_kill_credit()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer("Tagger");
        GameNPC townGuard = game.SpawnNpc(() => new GameNPC(), "Dvalin Guard", near: player).Value;

        Assert.Equal(0, KillCreditCount(player, game, mob =>
        {
            Hit(mob, player.Value, 10);
            Hit(mob, townGuard, mob.Health);
            mob.ProcessDeath(townGuard, null);
        }));
    }

    [Fact]
    public void Army_finished_mob_gives_kill_credit()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer("Bonedancer");
        (_, BdMeleeSubPet minion) = SpawnArmy(game, player);

        Assert.Equal(1, KillCreditCount(player, game, mob =>
        {
            Hit(mob, minion, mob.Health);
            mob.ProcessDeath(minion, null);
        }));
    }

    private static int KillCreditCount(GameLabPlayer player, GameLabWorld game, Action<GameNPC> kill)
    {
        GameNPC mob = SpawnMob(game, player);
        int credits = 0;
        DOLEventHandler handler = (e, sender, args) =>
        {
            if (args is EnemyKilledEventArgs killed && killed.Target == mob)
                Interlocked.Increment(ref credits);
        };

        GameEventMgr.AddHandler(player.Value, GameLivingEvent.EnemyKilled, handler);
        try
        {
            kill(mob);
        }
        finally
        {
            GameEventMgr.RemoveHandler(player.Value, GameLivingEvent.EnemyKilled, handler);
        }

        return credits;
    }

    // Real attacks also register the attacker; death-time kill credit is handed out from that list.
    private static void Hit(GameNPC mob, GameLiving attacker, int damage)
    {
        mob.attackComponent.AttackerTracker.AddOrUpdate(attacker, true, GameLoop.GameLoopTime + 60_000);
        mob.TakeDamage(attacker, eDamageType.Slash, damage, 0);
    }

    private static GameNPC SpawnMob(GameLabWorld game, GameLabPlayer player)
    {
        GameNPC mob = game.SpawnNpc(() => new GameNPC(), "named mob", near: player).Value;
        mob.Realm = eRealm.None;
        mob.Level = player.Value.Level;
        return mob;
    }

    private static (GameSummonedPet Commander, BdMeleeSubPet Minion) SpawnArmy(GameLabWorld game, GameLabPlayer player)
    {
        var commander = (GameSummonedPet)game.SpawnNpc(
            () => new GameSummonedPet(new NpcTemplate()), "bone commander", near: player).Value;
        commander.SetOwnBrain(new ControlledMobBrain(player.Value));

        var minion = (BdMeleeSubPet)game.SpawnNpc(
            () => new BdMeleeSubPet(new NpcTemplate()), "bone minion", near: player).Value;
        minion.SetOwnBrain(new BdMeleeBrain(commander));
        return (commander, minion);
    }
}
