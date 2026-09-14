using System;
using DOL.GS.Spells;

namespace DOL.GS
{
    public class StatBuffECSEffect : ECSGameSpellEffect
    {
        public StatBuffECSEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }

        public override void OnStartEffect()
        {
            base.OnStartEffect();

            //if (OwnerPlayer != null && GamePlayer.SelfBuffChargeIDs.Contains(SpellHandler.Spell.ID))
           //     OwnerPlayer.ActiveBuffCharges++;

            if (SpellHandler is not PropertyChangingSpell propertyChangingSpell)
                return;

            Span<eProperty> properties = stackalloc eProperty[EffectHelper.MAX_PROPERTIES_PER_EFFECT];
            int propertyCount = EffectHelper.FillPropertiesFromEffect(EffectType, properties);

            for (int i = 0; i < propertyCount; i++)
                ApplyBonus(Owner, propertyChangingSpell.BonusCategory1, properties[i], SpellHandler.Spell.Value, Effectiveness, false);

            // Let's not bother checking the effect type and simply attempt to start every regeneration timer instead.
            // This will also update health, endurance, and power if they're above their max amount.
            Owner.StartHealthRegeneration();
            Owner.StartEnduranceRegeneration();
            Owner.StartPowerRegeneration();

            // "You feel more dexterous!"
            // "{0} looks more agile!"
            OnEffectStartsMsg(true, true, true);
        }

        public override void OnStopEffect()
        {
            base.OnStopEffect();

            //if (OwnerPlayer != null && GamePlayer.SelfBuffChargeIDs.Contains(SpellHandler.Spell.ID))
            //    OwnerPlayer.ActiveBuffCharges--;

            if (SpellHandler is not PropertyChangingSpell propertyChangingSpell)
                return;

            Span<eProperty> properties = stackalloc eProperty[EffectHelper.MAX_PROPERTIES_PER_EFFECT];
            int propertyCount = EffectHelper.FillPropertiesFromEffect(EffectType, properties);

            for (int i = 0; i < propertyCount; i++)
                ApplyBonus(Owner, propertyChangingSpell.BonusCategory1, properties[i], SpellHandler.Spell.Value, Effectiveness, true);

            // Let's not bother checking the effect type and simply attempt to start every regeneration timer instead.
            // This will also update health, endurance, and power if they're above their max amount.
            Owner.StartHealthRegeneration();
            Owner.StartEnduranceRegeneration();
            Owner.StartPowerRegeneration();

            // "Your agility returns to normal."
            // "{0} loses their graceful edge.""
            OnEffectExpiresMsg(true, false, true);
        }
        
        public override bool IsBetterThan(ECSGameEffect effect)
        {
            // Endurance buffs are ranked on value, then sprint cost reduction (Damage), then level. Ties keep the existing effect.
            if (EffectType is eEffect.EnduranceRegenBuff)
            {
                Spell mine = SpellHandler.Spell;
                Spell theirs = effect.SpellHandler.Spell;

                if (mine.Value != theirs.Value)
                    return mine.Value > theirs.Value;

                if (mine.Damage != theirs.Damage)
                    return mine.Damage > theirs.Damage;

                return mine.Level > theirs.Level;
            }

            return base.IsBetterThan(effect);
        }
    }
}
