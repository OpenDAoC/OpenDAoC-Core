using System;

namespace DOL.GS.PropertyCalc
{
    /// <summary>
    /// The endurance regen rate calculator
    /// 
    /// BuffBonusCategory1 is used for all buffs
    /// BuffBonusCategory2 is used for all debuffs (positive values expected here)
    /// BuffBonusCategory3 unused
    /// BuffBonusCategory4 unused
    /// BuffBonusMultCategory1 unused
    /// </summary>
    [PropertyCalculator(eProperty.EnduranceRegenerationAmount)]
    public class EnduranceRegenerationAmountCalculator : PropertyCalculator
    {
        public EnduranceRegenerationAmountCalculator() { }

        public override int CalcValue(GameLiving living, eProperty property)
        {
            // In 1.65, tireless is supposed to run on its own timer and regenerate 1 endurance per (9 - level) seconds. Works in and out combat, but is notoriously bad.
            // The way endurance regeneration currently works doesn't allow for it to be implemented that way and we're still using Atlas' version of tireless instead.
            // It has a max level of 1, and always adds 1 endurance per tick.

            /*    Patch 1.87 - COMBAT AND REGENERATION CHANGES
                - The bonus to regeneration while standing out of combat has been greatly increased. The amount of ticks 
                    a player receives while standing has been doubled and it will now match the bonus to regeneration while sitting.
                    Players will no longer need to sit to regenerate faster.
                - Fatigue now regenerates at the standing rate while moving.
            */

            /* Current implementation:
                - Tireless stacks with other endu regens, to a maximum of 5 (ENDURANCE_BUFF_REGEN_CAP).
                - All classes get Tireless 1 at level 5
                - All classes get Tireless 2 at level 36
                - For all classes without access to melee styles, tireless deactivates during combat
                - Max endurance regen count is 5, buffed endurance regen takes priority over Tireless (so that players who receive buffed endu regen 5 will not miss out on the deactivation of endu regen from being in combat)
            */

            int debuff = living.SpecBuffBonusCategory[property];

            if (debuff < 0)
                debuff = -debuff;

            // Buffs that allow endurance regen even in combat and while moving.
            double regen = living.BaseBuffBonusCategory[property] + living.ItemBonus[property];

            // Tireless only works in combat for players that can use melee styles.
            if (!living.InCombat || living is GamePlayer gamePlayer && gamePlayer.HasMeleeStyles())
                regen += living.AbilityBonus[property];

            // Clamp the regen value coming from all sources to a maximum defined by the server properties.
            regen = Math.Clamp(regen, 0.0, ServerProperties.Properties.ENDURANCE_BUFF_REGEN_CAP);

            // Apply any debuffs after clamping, otherwise endo 5 + tireless 2 would be better than the cap.
            regen += debuff;

            // If the player is not in combat and not sprinting, add a bonus to regen.
            if (!living.InCombat && (living is not GamePlayer player || !player.IsSprinting))
                regen += 5;

            regen *= ServerProperties.Properties.ENDURANCE_REGEN_AMOUNT_MODIFIER;
            return Math.Max(0, (int) regen);
        }
    }
}
