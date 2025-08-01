using System;
using DOL.Database;
using DOL.GS.PropertyCalc;

namespace DOL.GS.RealmAbilities
{
    /// <summary>
    /// Avoidance of Magic RA, reduces magical damage and CC reduction TODO: confirm CC reduction
    /// </summary>
    public class AtlasOF_AvoidanceOfMagicAbility : AvoidanceOfMagicAbility
	{
		public override int MaxLevel => 9;
		public AtlasOF_AvoidanceOfMagicAbility(DbAbility dba, int level) : base(dba, level) { }
		public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperLowScaling(level); }
		public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
	}
}