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
            if (living is GameKeepDoor door)
            {
                // Thidranki uses its own absorption setting
                double absorption = door.CurrentZone is { ID: OldThidranki.ZoneId } ? Properties.THIDRANKI_DOOR_ABSORPTION : Properties.KEEP_DOOR_ABSORPTION;
                return (int)(absorption * 100);
            } else if (living is GameKeepComponent component)
            {
                // Thidranki uses its own absorption setting
                double absorption = component.CurrentZone is { ID: OldThidranki.ZoneId } ? Properties.THIDRANKI_WALL_ABSORPTION : Properties.KEEP_WALL_ABSORPTION;
                return (int)(absorption * 100);
            }

            int absorb = living.BaseBuffBonusCategory[property];
            absorb -= Math.Abs(living.DebuffCategory[property]);
            absorb += living.ItemBonus[property];
            absorb += living.AbilityBonus[property];
            return Math.Min(MAX, absorb);
        }
    }
}
