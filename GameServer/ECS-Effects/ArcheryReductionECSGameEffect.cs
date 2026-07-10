using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Spells;

namespace DOL.GS
{
    [SpellHandlerAttribute(eSpellType.ArcheryReduction)]
    public class ArcheryReductionSpellHandler : SpellHandler
    {
        public bool AllowVolleyFromCaster { get; set; }

        public override bool HasPositiveEffect => false;

        public ArcheryReductionSpellHandler(GameLiving caster, Spell spell, SpellLine line)
            : base(caster, spell, line) { }

        public override void ApplyEffectOnTarget(GameLiving target)
        {
            if (target is not GamePlayer)
                return;

            base.ApplyEffectOnTarget(target);
        }

        public override ECSGameSpellEffect CreateECSEffect(in ECSGameEffectInitParams initParams)
        {
            ArcheryReductionECSGameEffect effect = ECSGameEffectFactory.Create(initParams, static (in i) => new ArcheryReductionECSGameEffect(i));
            effect.AllowVolleyFromCaster = AllowVolleyFromCaster;
            return effect;
        }
    }

    public class ArcheryReductionECSGameEffect : ECSGameSpellEffect
    {
        public const ushort IconId = 14809;
        public const ushort TooltipId = 64809;

        public static readonly Spell Spell = new(new DbSpell
        {
            Name = "Archery Reduction",
            Description = "Blocks Critical Shot and blocks Volley from other attackers for 30 seconds.",
            Icon = IconId,
            TooltipId = TooltipId,
            Target = eSpellTarget.ENEMY.ToString(),
            Range = 0,
            Power = 0,
            CastTime = 0,
            Type = eSpellType.ArcheryReduction.ToString(),
            Duration = 30,
            Value = 100,
        }, 1);
        public static readonly SpellLine SpellLine = new("ArcheryReduction", "Archery Reduction", "none", false);

        public ArcheryReductionECSGameEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
        }

        public bool AllowVolleyFromCaster { get; set; }

        public bool TryNegateVolleyAttack(AttackData ad)
        {
            if (!ShouldNegateVolleyAttack(ad))
                return false;

            ad.Damage = 0;
            ad.CriticalDamage = 0;
            ad.StyleDamage = 0;
            return true;
        }

        public bool ShouldNegateVolleyAttack(AttackData ad)
        {
            if (ad.AttackType is not AttackData.eAttackType.Ranged)
                return false;

            eRangedAttackType rangedAttackType = ad.Attacker?.attackComponent?.weaponAction?.RangedAttackType ?? eRangedAttackType.Normal;

            if (rangedAttackType is not eRangedAttackType.Volley)
                return false;

            return !AllowVolleyFromCaster || ad.Attacker != SpellHandler.Caster;
        }
    }
}
