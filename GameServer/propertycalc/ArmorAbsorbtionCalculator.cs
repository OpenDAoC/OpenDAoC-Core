using System;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;

namespace DOL.GS.PropertyCalc
{
    [PropertyCalculator(eProperty.ArmorAbsorption)]
    public class ArmorAbsorptionCalculator : PropertyCalculator
    {
        private static int MAX = 50;

        public override int CalcValue(GameLiving living, eProperty property)
        {
            if (living is GameKeepDoor)
            {
                return (int)(Properties.KEEP_DOOR_ABSORPTION * 100);
            } else if (living is GameKeepComponent)
            {
                return (int)(Properties.KEEP_WALL_ABSORPTION * 100);
            }

            int absorb = living.BaseBuffBonusCategory[property];
            absorb -= Math.Abs(living.DebuffCategory[property]);
            absorb += living.ItemBonus[property];
            absorb += living.AbilityBonus[property];
            return Math.Min(MAX, absorb);
        }
    }
}
