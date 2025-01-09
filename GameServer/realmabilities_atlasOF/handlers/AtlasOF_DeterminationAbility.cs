using System;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Effects;
using DOL.GS.SkillHandler;

namespace DOL.GS.RealmAbilities
{
	/// <summary>
	/// Determination
	/// </summary>
	public class AtlasOF_DeterminationAbility : DeterminationAbility
	{
		public AtlasOF_DeterminationAbility(DbAbility dba, int level) : base(dba, level) { }

		public override int MaxLevel { get { return 9; } }
		public override int CostForUpgrade(int level)
		{
			switch (level)
			{
				case 0:
				case 1: 
				case 2:
					return 1;
				case 3:
				case 4: 
					return 2;
				case 5: 
				case 6:
					return 3;
				case 7: return 4;
				case 8: return 5;
				case 9: return 5;
				default: return 1000;
			}
		}
		public override int GetAmountForLevel(int level)
		{
			if (level < 1) return 0;

			switch (level)
			{
				case 1: 
					return 8;
				case 2:
					return 16;
				case 3:
					return 22;
				case 4: 
					return 28;
				case 5: 
					return 34;
				case 6:
					return 40;
				case 7:
					return 45;
				case 8: 
					return 50;
				case 9: return 55;
				default: return 1000;
			}
		}
	}
	public class AtlasOF_DeterminationHybridAbility : AtlasOF_DeterminationAbility
	{
		public AtlasOF_DeterminationHybridAbility(DbAbility dba, int level) : base(dba, level) { }
		public override int MaxLevel { get { return 3; } }
	}
}