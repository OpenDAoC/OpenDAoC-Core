using System;
using System.Collections.Generic;
using DOL.GS.PlayerClass;
using DOL.GS.Spells;

namespace DOL.GS
{
    public class StatDebuffECSEffect : ECSGameSpellEffect
    {
        private bool _isForcedToSpecDebuff;

        public StatDebuffECSEffect(in ECSGameEffectInitParams initParams) : base(initParams)
        {
            if (initParams.SpellHandler.Spell.SpellType is eSpellType.UnbreakableSpeedDecrease)
                TriggersImmunity = true;

            // Read without caching a conversion in the shared spell's custom values.
            if (TriggersImmunity && initParams.SpellHandler.Spell.CustomParamsDictionary.TryGetValue("SnareImmunityDuration", out object value) &&
                int.TryParse(value is List<string> { Count: > 0 } values ? values[0] : value as string, out int duration) && duration > 0)
                ImmunityDuration = duration;
        }

        public override void OnStartEffect()
        {
            base.OnStartEffect();

            if (Owner is GamePlayer player)
                TryDebuffInterrupt(SpellHandler.Spell, player, SpellHandler.Caster);

            // Force Champion's stat debuffs to be applied as spec debuffs (see `StatCalculator`).
            if (SpellHandler.Caster is GamePlayer playerCaster &&
                playerCaster.CharacterClass is ClassChampion &&
                SpellHandler.SpellLine.KeyName is GlobalSpellsLines.Valor &&
                (EffectHelper.GetPlayerUpdateFromEffect(EffectType) & EffectHelper.PlayerUpdate.Stats) != 0)
            {
                _isForcedToSpecDebuff = true;
            }

            if (EffectType is eEffect.MovementSpeedDebuff)
            {
                double effectiveValue = SpellHandler.Spell.Value * Effectiveness;
                Owner.BuffBonusMultCategory1.Set((int) eProperty.MaxSpeed, this, 1.0 - effectiveValue * 0.01);
                Owner.OnMaxSpeedChange();
            }
            else
            {
                if (SpellHandler is not PropertyChangingSpell propertyChangingSpell)
                    return;

                Span<eProperty> properties = stackalloc eProperty[EffectHelper.MAX_PROPERTIES_PER_EFFECT];
                int propertyCount = EffectHelper.FillPropertiesFromEffect(EffectType, properties);

                for (int i = 0; i < propertyCount; i++)
                    ApplyBonus(Owner, _isForcedToSpecDebuff ? eBuffBonusCategory.SpecDebuff : propertyChangingSpell.BonusCategory1, properties[i], SpellHandler.Spell.Value, Effectiveness, true);
            }

            // "Your agility is suppressed!"
            // "{0} seems uncoordinated!"
            OnEffectStartsMsg(true, true, true);
            TryTrackGroupFightMovementControl();
        }

        public override void OnStopEffect()
        {
            base.OnStartEffect();

            if (EffectType is eEffect.MovementSpeedDebuff)
            {
                Owner.BuffBonusMultCategory1.Remove((int) eProperty.MaxSpeed, this);
                Owner.OnMaxSpeedChange();
            }
            else
            {
                if (SpellHandler is not PropertyChangingSpell propertyChangingSpell)
                    return;

                Span<eProperty> properties = stackalloc eProperty[EffectHelper.MAX_PROPERTIES_PER_EFFECT];
                int propertyCount = EffectHelper.FillPropertiesFromEffect(EffectType, properties);

                for (int i = 0; i < propertyCount; i++)
                    ApplyBonus(Owner, _isForcedToSpecDebuff ? eBuffBonusCategory.SpecDebuff : propertyChangingSpell.BonusCategory1, properties[i], SpellHandler.Spell.Value, Effectiveness, false);
            }

            // Let's not bother checking the effect type and simply attempt to start every regeneration timer instead.
            Owner.StartHealthRegeneration();
            Owner.StartEnduranceRegeneration();
            Owner.StartPowerRegeneration();

            // "Your coordination returns."
            // "{0}'s coordination returns."
            OnEffectExpiresMsg(true, false, true);
        }

        public static void TryDebuffInterrupt(Spell spell, GamePlayer player, GameLiving caster)
        {
            if (spell.ID is not 10031 and //BD insta debuffs
                not 10032 and
                not 10033 and
                not 9631 and //reaver pbae insta melee damage reductions
                not 9632 and
                not 9633 and
                not 9634 and
                not 9635 and
                not 9636 and
                not 9637 and
                not 9601 and //reaver pbae insta abs reductions
                not 9602 and
                not 9603 and
                not 9604 and
                not 9605 and
                not 9606 and
                not 4280 and // [BT] enchanter instant meleedmgdebuffs
                not 4281 and
                not 4282 and
                not 4283)
                return;

            player?.StartInterruptTimer(player.SpellInterruptDuration, AttackData.eAttackType.Spell, caster);
        }

        private void TryTrackGroupFightMovementControl()
        {
            if (IsBeingReplaced || EffectType is not eEffect.MovementSpeedDebuff)
                return;

            if (SpellHandler?.Caster is not GamePlayer caster || Owner is not GamePlayer target || caster.Realm == target.Realm)
                return;

            eSpellType spellType = SpellHandler.Spell.SpellType;

            if (spellType is eSpellType.StyleSpeedDecrease)
                Services.PvPFightTrackingService.OnGroupPvPPeel(caster, target);
            else if (IsCastCrowdControlSnareOrRoot(spellType))
                Services.PvPFightTrackingService.OnGroupPvPCrowdControl(caster, target);
        }

        private static bool IsCastCrowdControlSnareOrRoot(eSpellType spellType)
        {
            return spellType is
                eSpellType.SpeedDecrease or
                eSpellType.UnbreakableSpeedDecrease or
                eSpellType.DamageSpeedDecrease or
                eSpellType.DamageSpeedDecreaseNoVariance or
                eSpellType.HereticSpeedDecrease or
                eSpellType.HereticDamageSpeedDecrease or
                eSpellType.VampSpeedDecrease or
                eSpellType.WarlockSpeedDecrease or
                eSpellType.MLUnbreakableSnare or
                eSpellType.TangleSnare;
        }
    }
}
