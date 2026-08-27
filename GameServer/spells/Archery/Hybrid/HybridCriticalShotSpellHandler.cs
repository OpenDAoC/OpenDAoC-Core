using System;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Hybrid (spell-cast-bar) version of Critical Shot. Single target, no cooldown (matches
    /// 'CriticalShotAbilityHandler', which is purely endurance-gated).
    /// </summary>
    [SpellHandler(eSpellType.HybridCriticalShot)]
    public class HybridCriticalShotSpellHandler : HybridArcheryShotSpellHandler
    {
        public override int CalculateCastingTime()
        {
            // 'AttackComponent.AttackSpeed()' reads 'RangedAttackType' to apply Critical Shot's draw-time penalty
            // (2x at rank 1, tapering to 1.2x at rank 9 — 'GetAbilityLevel(Abilities.Critical_Shot)'), so it's
            // flipped for the duration of this single synchronous call only — never left set, so an interrupted
            // cast can't leave a stale Critical Shot state behind.
            GamePlayer player = (GamePlayer) Caster;
            RangeAttackComponent rangeAttackComponent = player.rangeAttackComponent;
            eRangedAttackType previous = rangeAttackComponent.RangedAttackType;
            rangeAttackComponent.RangedAttackType = eRangedAttackType.Critical;
            int castTime = player.attackComponent.AttackSpeed(player.ActiveWeapon);
            rangeAttackComponent.RangedAttackType = previous;
            return castTime;
        }

        protected override void PerformShot(GameLiving target)
        {
            target = ResolveTargetForFiring();

            if (target == null)
                return;

            // Same level-based effectiveness multiplier as a normal Critical Shot ('AttackAction.PrepareRangedAttack').
            double levelModifier = 2 + (Caster.EffectiveLevel - target.EffectiveLevel) * 0.075;
            double effectiveness = Math.Clamp(levelModifier, 1.1, 2.0);
            FireArrow(target, eRangedAttackType.Critical, effectiveness);
        }

        public HybridCriticalShotSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
    }
}
