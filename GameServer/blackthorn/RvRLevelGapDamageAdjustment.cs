using System;
using DOL.AI.Brain;
using DOL.GS.ServerProperties;

namespace DOL.GS;

/// <summary>
/// Tunable damage-only normalization for opposing player-owned combatants in RvR.
/// This deliberately does not change effective level, stats, specializations, hit chance,
/// resist chance, or any non-damage combat mechanic.
/// </summary>
public static class RvRLevelGapDamageAdjustment
{
    public static void Apply(AttackData attackData)
    {
        if (!Properties.ENABLE_RVR_LEVEL_GAP_DAMAGE_NORMALIZATION ||
            attackData?.Attacker == null ||
            attackData.Target == null ||
            attackData.AttackType is AttackData.eAttackType.Siege)
        {
            return;
        }

        GamePlayer attackerOwner = ResolvePlayerOwner(attackData.Attacker);
        GamePlayer targetOwner = ResolvePlayerOwner(attackData.Target);

        if (attackerOwner == null ||
            targetOwner == null ||
            ReferenceEquals(attackerOwner, targetOwner) ||
            attackerOwner.Realm is eRealm.None ||
            targetOwner.Realm is eRealm.None ||
            attackerOwner.Realm == targetOwner.Realm ||
            !IsInRvR(attackData.Attacker) ||
            !IsInRvR(attackData.Target))
        {
            return;
        }

        var curve = new RvRLevelGapDamageCurve(
            Properties.RVR_LEVEL_GAP_MINIMUM_LEVEL,
            Properties.RVR_LEVEL_GAP_MAXIMUM_LEVEL,
            Properties.RVR_LEVEL_GAP_PHYSICAL_OUTGOING_MAX,
            Properties.RVR_LEVEL_GAP_PHYSICAL_INCOMING_MIN,
            Properties.RVR_LEVEL_GAP_MAGIC_OUTGOING_MAX,
            Properties.RVR_LEVEL_GAP_MAGIC_INCOMING_MIN,
            Properties.RVR_LEVEL_GAP_UNSCALED_LEVELS,
            Properties.RVR_LEVEL_GAP_CURVE_EXPONENT);
        RvRLevelGapDamageMultipliers multipliers = curve.Calculate(attackerOwner.Level, targetOwner.Level);

        double multiplier;
        if (IsPhysical(attackData))
            multiplier = multipliers.Physical;
        else if (attackData.AttackType is AttackData.eAttackType.Spell || attackData.SpellHandler != null)
            multiplier = multipliers.Magic;
        else
            return;

        if (multiplier == 1.0)
            return;

        attackData.Damage = Scale(attackData.Damage, multiplier);
        attackData.CriticalDamage = Scale(attackData.CriticalDamage, multiplier);

        // StyleDamage is display-only and already included in Damage, but it must match the
        // normalized total shown in combat messages.
        attackData.StyleDamage = Scale(attackData.StyleDamage, multiplier);
    }

    private static GamePlayer ResolvePlayerOwner(GameLiving combatant)
    {
        if (combatant is GamePlayer player)
            return player;

        if (combatant is GameNPC { Brain: IControlledBrain controlledBrain })
            return controlledBrain.GetPlayerOwner();

        return null;
    }

    private static bool IsInRvR(GameLiving combatant) =>
        combatant.CurrentZone?.IsRvR == true || combatant.CurrentRegion?.IsRvR == true;

    private static bool IsPhysical(AttackData attackData) =>
        attackData.IsMeleeAttack ||
        attackData.AttackType is AttackData.eAttackType.Ranged ||
        attackData.SpellHandler?.Spell.SpellType is eSpellType.Archery;

    private static int Scale(int damage, double multiplier)
    {
        if (damage <= 0)
            return damage;

        return (int)Math.Round(damage * multiplier, MidpointRounding.AwayFromZero);
    }
}

public readonly record struct RvRLevelGapDamageMultipliers(double Physical, double Magic)
{
    public static readonly RvRLevelGapDamageMultipliers Unchanged = new(1.0, 1.0);
}

public readonly record struct RvRLevelGapDamageCurve(
    int MinimumLevel,
    int MaximumLevel,
    double MaximumPhysicalOutgoingMultiplier,
    double MinimumPhysicalIncomingMultiplier,
    double MaximumMagicOutgoingMultiplier,
    double MinimumMagicIncomingMultiplier,
    int UnscaledLevelGap,
    double Exponent)
{
    public RvRLevelGapDamageMultipliers Calculate(int attackerLevel, int targetLevel)
    {
        if (MinimumLevel >= MaximumLevel ||
            attackerLevel < MinimumLevel || attackerLevel > MaximumLevel ||
            targetLevel < MinimumLevel || targetLevel > MaximumLevel ||
            attackerLevel == targetLevel)
        {
            return RvRLevelGapDamageMultipliers.Unchanged;
        }

        int totalLevelSpan = MaximumLevel - MinimumLevel;
        int levelGap = Math.Abs(attackerLevel - targetLevel);
        int unscaledLevelGap = Math.Clamp(UnscaledLevelGap, 0, totalLevelSpan - 1);
        if (levelGap <= unscaledLevelGap)
            return RvRLevelGapDamageMultipliers.Unchanged;

        double progress = (levelGap - unscaledLevelGap) / (double)(totalLevelSpan - unscaledLevelGap);
        progress = Math.Clamp(progress, 0.0, 1.0);
        double exponent = Exponent > 0 ? Exponent : 1.0;
        if (exponent != 1.0)
            progress = Math.Pow(progress, exponent);

        if (attackerLevel < targetLevel)
        {
            return new RvRLevelGapDamageMultipliers(
                Lerp(1.0, Math.Max(1.0, MaximumPhysicalOutgoingMultiplier), progress),
                Lerp(1.0, Math.Max(1.0, MaximumMagicOutgoingMultiplier), progress));
        }

        return new RvRLevelGapDamageMultipliers(
            Lerp(1.0, Math.Clamp(MinimumPhysicalIncomingMultiplier, 0.0, 1.0), progress),
            Lerp(1.0, Math.Clamp(MinimumMagicIncomingMultiplier, 0.0, 1.0), progress));
    }

    private static double Lerp(double from, double to, double amount) => from + (to - from) * amount;
}
