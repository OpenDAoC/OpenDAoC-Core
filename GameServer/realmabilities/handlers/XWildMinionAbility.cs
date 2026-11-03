using System;
using DOL.Database;

namespace DOL.GS.RealmAbilities
{
	public class XWildMinionAbility : RAPropertyEnhancer
	{
		public XWildMinionAbility(DbAbility dba, int level)
			: base(dba, level, eProperty.Undefined)
		{
		}

		protected override string ValueUnit { get { return "%"; } }

		public override int GetAmountForLevel(int level)
		{
            if (ServerProperties.Properties.USE_NEW_PASSIVES_RAS_SCALING)
            {
                if (level < 1) return 0;
                switch (level)
                {
                    case 1: return 3;
                    case 2: return 6;
                    case 3: return 9;
                    case 4: return 12;
                    case 5: return 15;
                    case 6: return 19;
                    case 7: return 23;
                    case 8: return 27;
                    case 9: return 31;
                    default: return 31;
                }
            }
            else
            {
                if (level < 1) return 0;
                switch (level)
                {
                    case 1: return 5;
                    case 2: return 10;
                    case 3: return 15;
                    case 4: return 20;
                    case 5: return 25;
                    default: return 25;
                }
            }
		}
	}
}
