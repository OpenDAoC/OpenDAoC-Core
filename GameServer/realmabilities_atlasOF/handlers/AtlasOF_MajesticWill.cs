using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Effects;
using DOL.GS.Spells;

namespace DOL.GS.RealmAbilities
{

    public class AtlasOF_MajesticWill : RAPropertyEnhancer
	{
        public AtlasOF_MajesticWill(DbAbility dba, int level) : base(dba, level, eProperty.Undefined) { }

        public override int MaxLevel { get { return 9; } }
        public override int CostForUpgrade(int currentLevel)
		{
			switch (currentLevel)
			{
				case 0: return 1;
				case 1: return 1;
				case 2: return 2;
				case 3: return 3;
				case 4: return 3;
				case 5: return 5;
				case 6: return 5;
				case 7: return 7;
				case 8: return 7;
				default: return 1000;
			}
		}

		public override int GetAmountForLevel(int level)
		{
			if (level < 1) { return 0; }
			switch (level)
			{
				case 1: return 1;
				case 2: return 2;
				case 3: return 3;
				case 4: return 4;
				case 5: return 5;
				case 6: return 6;
				case 7: return 7;
				case 8: return 8;
				case 9: return 9;

				default: return 0;
			}
		}
		protected override string ValueUnit { get { return "%"; } }

		public override IList<string> DelveInfo
        {
            get
            {
                var delveInfoList = new List<string>(base.DelveInfo);
                delveInfoList[0] = "Decreases your base chance for spell resists or misses by the listed percentage.";
                delveInfoList.Add("");
                delveInfoList.Add("Passive Ability");
                return delveInfoList;
            }
        }
    }
}
