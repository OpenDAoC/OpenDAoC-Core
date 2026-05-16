using DOL.GS;
using DOL.GS.Spells;

namespace Blackthorn.GameServer.IntegrationTests.Infrastructure;

public sealed class NaturalLanguageGameplayRunner
{
    public GameplayScenarioResult Run(string request)
    {
        if (IsMasteryOfConcentrationInterruptRequest(request))
            return RunMasteryOfConcentrationInterruptScenario(request);

        if (IsWarriorStrengthBuffDamageRequest(request))
            return RunWarriorStrengthBuffDamageScenario(request);

        throw new NotSupportedException($"No gameplay scenario mapping exists for: {request}");
    }

    private static bool IsMasteryOfConcentrationInterruptRequest(string request)
    {
        return GameplayScenario.IsMasteryOfConcentration(request)
            && request.Contains("interrupt", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsWarriorStrengthBuffDamageRequest(string request)
    {
        return request.Contains("warrior", StringComparison.OrdinalIgnoreCase)
            && request.Contains("strength", StringComparison.OrdinalIgnoreCase)
            && request.Contains("buff", StringComparison.OrdinalIgnoreCase)
            && request.Contains("damage", StringComparison.OrdinalIgnoreCase);
    }

    private static GameplayScenarioResult RunMasteryOfConcentrationInterruptScenario(string request)
    {
        var scenario = GameplayScenario.Start();
        var caster = scenario.CreatePlayer("Scenario Wizard")
            .AsWizard()
            .WithRealmAbility("Mastery of Concentration")
            .Build();

        var attacker = scenario.CreatePlayer("Scenario Armsman")
            .AsArmsman()
            .Build();

        scenario.PlaceFacing(caster, attacker);
        scenario.UseRealmAbility(caster, "Mastery of Concentration");

        SpellHandler cast = scenario.BeginCasting(caster, "Scenario Fireball");
        scenario.MeleeAttack(attacker, caster);

        bool stillCasting = caster.castingComponent.SpellHandler == cast && cast.IsInCastingPhase;
        bool interrupted = cast.CastState == eCastState.Interrupted
            || caster.castingComponent.SpellHandler == null
            || !string.IsNullOrWhiteSpace(caster.LastInterruptMessage);

        return new GameplayScenarioResult(
            request,
            Passed: stillCasting && !interrupted,
            Summary: stillCasting && !interrupted
                ? "Mastery of Concentration remained active and the caster kept casting through the melee interrupt attempt."
                : "The caster was interrupted or stopped casting while Mastery of Concentration was active.",
            CasterWasStillCasting: stillCasting,
            CasterInterruptMessage: caster.LastInterruptMessage,
            CasterHadMasteryOfConcentration: caster.effectListComponent.ContainsEffectForEffectType(eEffect.MasteryOfConcentration));
    }

    private static GameplayScenarioResult RunWarriorStrengthBuffDamageScenario(string request)
    {
        var scenario = GameplayScenario.Start();
        var warrior = scenario.CreatePlayer("Scenario Warrior")
            .AsWarrior()
            .Build();

        var target = scenario.CreatePlayer("Scenario Hero")
            .AsHero()
            .Build();

        scenario.EquipOneHandSlashingWeapon(warrior);
        scenario.EquipChainArmor(target);

        MeleeDamageSnapshot before = scenario.MeasureMeleeDamage(warrior, target);
        scenario.ApplyStrengthBuff(warrior, amount: 75);
        MeleeDamageSnapshot after = scenario.MeasureMeleeDamage(warrior, target);

        bool damageIncreased = after.Damage > before.Damage;
        bool strengthIncreased = after.Strength > before.Strength;
        bool weaponSkillIncreased = after.WeaponSkill > before.WeaponSkill;

        return new GameplayScenarioResult(
            request,
            Passed: damageIncreased && strengthIncreased && weaponSkillIncreased,
            Summary: damageIncreased
                ? $"The Warrior's damage increased from {before.Damage} to {after.Damage} after the Strength buff."
                : $"The Warrior's damage did not increase after the Strength buff; before={before.Damage}, after={after.Damage}.",
            CasterWasStillCasting: false,
            CasterInterruptMessage: null,
            CasterHadMasteryOfConcentration: false,
            DamageBefore: before.Damage,
            DamageAfter: after.Damage,
            StrengthBefore: before.Strength,
            StrengthAfter: after.Strength,
            WeaponSkillBefore: before.WeaponSkill,
            WeaponSkillAfter: after.WeaponSkill);
    }
}

public sealed record GameplayScenarioResult(
    string Request,
    bool Passed,
    string Summary,
    bool CasterWasStillCasting,
    string? CasterInterruptMessage,
    bool CasterHadMasteryOfConcentration,
    int? DamageBefore = null,
    int? DamageAfter = null,
    int? StrengthBefore = null,
    int? StrengthAfter = null,
    double? WeaponSkillBefore = null,
    double? WeaponSkillAfter = null);
