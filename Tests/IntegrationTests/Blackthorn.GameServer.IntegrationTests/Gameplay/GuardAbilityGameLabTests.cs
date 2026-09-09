using System.Reflection;
using Blackthorn.GameLab;
using DOL.Database;
using DOL.GS;
using DOL.GS.SkillHandler;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
public sealed class GuardAbilityGameLabTests
{
    [Fact]
    public void Guard_creates_paired_effects_and_redirects_an_attack_to_the_guard()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer guard = game.SpawnPlayer(builder => builder
            .Named("Shield Bearer")
            .InRealm(eRealm.Albion)
            .AsClass(eCharacterClass.Armsman)
            .AtLevel(50));
        GameLabPlayer guarded = game.SpawnPlayer(builder => builder
            .Named("Protected Ally")
            .InRealm(eRealm.Albion)
            .AtLevel(50));
        GameLabPlayer attacker = game.SpawnPlayer(builder => builder
            .Named("Enemy")
            .InRealm(eRealm.Midgard)
            .AtLevel(50));
        GroupPlayers(guard.Value, guarded.Value);
        EquipShieldAndAbilities(game, guard.Value);
        SetRandomProvider(guarded.Value, new ZeroRandomProvider());

        guard.Value.TargetObject = guarded.Value;
        new GuardAbilityHandler().Execute(CreateAbility(Abilities.Guard, 3), guard.Value);
        game.AdvanceBy(TimeSpan.FromMilliseconds(1));

        GuardECSGameEffect guardEffect = Assert.Single(
            guard.Value.effectListComponent.GetAbilityEffects(eEffect.Guard).OfType<GuardECSGameEffect>(),
            effect => effect.Source == guard.Value && effect.Target == guarded.Value);
        GuardECSGameEffect guardedEffect = Assert.Single(
            guarded.Value.effectListComponent.GetAbilityEffects(eEffect.Guard).OfType<GuardECSGameEffect>(),
            effect => effect.Source == guard.Value && effect.Target == guarded.Value);
        Assert.Same(guardedEffect, guardEffect.PairedEffect);
        Assert.Same(guardEffect, guardedEffect.PairedEffect);

        var attack = new AttackData
        {
            Attacker = attacker.Value,
            Target = guarded.Value,
            AttackType = AttackData.eAttackType.MeleeOneHand,
            DamageType = eDamageType.Slash
        };

        bool intercepted = guarded.Value.attackComponent.CheckGuard(action: null, attack, stealthStyle: false);

        Assert.True(intercepted);
        Assert.Same(guarded.Value, attack.OriginalTarget);
        Assert.Same(guard.Value, attack.Target);
        Assert.True(attack.BlockChance > 0);
        Assert.Empty(game.Report.Errors);
    }

    [Fact]
    public void Guard_does_not_intercept_when_the_guard_moves_out_of_range()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer guard = game.SpawnPlayer("Shield Bearer");
        GameLabPlayer guarded = game.SpawnPlayer("Protected Ally");
        GameLabPlayer attacker = game.SpawnPlayer(builder => builder
            .Named("Enemy")
            .InRealm(eRealm.Midgard));
        GroupPlayers(guard.Value, guarded.Value);
        EquipShieldAndAbilities(game, guard.Value);
        SetRandomProvider(guarded.Value, new ZeroRandomProvider());
        guard.Value.TargetObject = guarded.Value;
        new GuardAbilityHandler().Execute(CreateAbility(Abilities.Guard, 3), guard.Value);
        game.AdvanceBy(TimeSpan.FromMilliseconds(1));
        guard.Value.X = guarded.Value.X + GuardAbilityHandler.GUARD_DISTANCE + 1;

        var attack = new AttackData
        {
            Attacker = attacker.Value,
            Target = guarded.Value,
            AttackType = AttackData.eAttackType.MeleeOneHand,
            DamageType = eDamageType.Slash
        };

        bool intercepted = guarded.Value.attackComponent.CheckGuard(action: null, attack, stealthStyle: false);

        Assert.False(intercepted);
        Assert.Null(attack.OriginalTarget);
        Assert.Same(guarded.Value, attack.Target);
        Assert.Empty(game.Report.Errors);
    }

    private static void GroupPlayers(GamePlayer leader, GamePlayer member)
    {
        var group = new Group(leader);
        Assert.True(group.AddMember(leader));
        Assert.True(group.AddMember(member));
    }

    private static void EquipShieldAndAbilities(GameLabWorld game, GamePlayer guard)
    {
        DbItemTemplate shieldTemplate = game.CreateItemTemplate("gamelab_guard_shield", "GameLab Guard Shield");
        shieldTemplate.Object_Type = (int)eObjectType.Shield;
        shieldTemplate.Item_Type = Slot.LEFTHAND;
        shieldTemplate.Type_Damage = 3;
        GameInventoryItem shield = GameInventoryItem.Create(shieldTemplate);

        Assert.True(guard.Inventory.AddItem(eInventorySlot.LeftHandWeapon, shield));
        guard.RefreshActiveWeapons();
        guard.AddAbility(CreateAbility(Abilities.Shield, 50), sendUpdates: false);
        guard.AddAbility(CreateAbility(Abilities.Guard, 3), sendUpdates: false);
    }

    private static Ability CreateAbility(string key, int level) =>
        new(key, key, string.Empty, id: 0, icon: 0, level, internalID: 0);

    private static void SetRandomProvider(GamePlayer player, IRandomProvider provider)
    {
        FieldInfo field = typeof(GamePlayer).GetField(
            "<RandomProvider>k__BackingField",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        field.SetValue(player, provider);
    }

    private sealed class ZeroRandomProvider : IRandomProvider
    {
        public bool Chance(RandomContext context, int chancePercent) => chancePercent > 0;
        public bool Chance(RandomContext context, double chancePercent) => chancePercent > 0;
        public double GetPseudoDouble(RandomContext context) => 0;
        public double GetPseudoDoubleIncl(RandomContext context) => 0;
    }
}
