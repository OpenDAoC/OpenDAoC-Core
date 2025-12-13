using System;
using DOL.AI.Brain;

namespace DOL.GS.PropertyCalc
{
    /// <summary>
    /// The critical hit chance calculator. Returns 0 .. 100 chance.
    ///
    /// BuffBonusCategory1 unused
    /// BuffBonusCategory2 unused
    /// BuffBonusCategory3 unused
    /// BuffBonusCategory4 for uncapped realm ability bonus
    /// BuffBonusMultCategory1 unused
    /// </summary>
    [PropertyCalculator(eProperty.CriticalMeleeHitChance)]
    public class CriticalMeleeHitChanceCalculator : PropertyCalculator
    {
        public override int CalcValue(GameLiving living, eProperty property)
        {
            if (EffectListService.GetEffectOnTarget(living, eEffect.Berserk) != null)
                return 100;
             
            if (living is GameNPC n)
            {
                if (n.EchoCamp != null) return 50;
                if (n.IsNamed) return 50;
            }

            int chance = living.OtherBonus[property] + living.AbilityBonus[property];

            if (living is GamePlayer)
                chance += 10;
            else if (living is GameNPC npc &&
                npc.Brain is IControlledBrain petBrain &&
                petBrain.GetPlayerOwner() is GamePlayer playerOwner)
            {
                if (npc is NecromancerPet)
                    chance += 10;

                if (playerOwner.GetAbility<RealmAbilities.AtlasOF_WildMinionAbility>() is RealmAbilities.AtlasOF_WildMinionAbility wildMinionAbility)
                    chance += wildMinionAbility.Amount;
            }

            // 50% hardcap.
            return Math.Min(chance, 50);
        }
    }
}
