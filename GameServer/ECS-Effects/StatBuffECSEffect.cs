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
            // A non-potion Endurance buff will only be better (and disable) the potion buff if the Endurance buff has a higher value than the potion buff.
            // If they are equal then the potion buff will be considered better due to the potential to have Long Wind.
            if (EffectType is eEffect.EnduranceRegenBuff)
            {
                if (effect.SpellHandler.Spell.Value < SpellHandler.Spell.Value)
                    return true;

                // make equal endo but higher level (more longwind) potions stronger
                if (effect.SpellHandler.Spell.Value == SpellHandler.Spell.Value && effect.SpellHandler.Spell.Level < SpellHandler.Spell.Level)
                    return true;
            }
            
            return base.IsBetterThan(effect);
        }
    }
}
