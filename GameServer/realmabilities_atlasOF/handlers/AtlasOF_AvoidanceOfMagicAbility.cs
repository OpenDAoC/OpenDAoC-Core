using System;
using DOL.Database;
using DOL.GS.PropertyCalc;

namespace DOL.GS.RealmAbilities
{
	/// <summary>
	/// Avoidance of Magic RA, reduces magical damage
	/// </summary>
	public class AtlasOF_AvoidanceOfMagicAbility : AvoidanceOfMagicAbility
	{
		public override int MaxLevel => 9;
		public AtlasOF_AvoidanceOfMagicAbility(DBAbility dba, int level) : base(dba, level) { }
		public override int GetAmountForLevel(int level) { 
			if (level < 1) return 0;

			switch (level)
			{
				case 1: return 2;
				case 2: return 3;
				case 3: return 5;
				case 4: return 7;
				case 5: return 10;
				case 6: return 12;
				case 7: return 15;
				case 8: return 17;
				case 9: return 20;
				default: return 15;
			} 
		}
		public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
	}
}