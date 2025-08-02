using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using DOL.Database;
using DOL.Language;


namespace DOL.GS.RealmAbilities
{
	public class AtlasOF_RAStrengthEnhancer : RAStrengthEnhancer
	{
		public override int MaxLevel => 9;
		public AtlasOF_RAStrengthEnhancer(DbAbility dba, int level) : base(dba, level) { }
		public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.GetNNFStatEnhancerAmountForLevel(level); }
    }

	public class AtlasOF_RAConstitutionEnhancer : RAConstitutionEnhancer
	{
		public override int MaxLevel => 9;
		public AtlasOF_RAConstitutionEnhancer(DbAbility dba, int level) : base(dba, level) { }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.GetNNFStatEnhancerAmountForLevel(level); }
    }

	public class AtlasOF_RAQuicknessEnhancer : RAQuicknessEnhancer
	{
		public override int MaxLevel => 9;
		public AtlasOF_RAQuicknessEnhancer(DbAbility dba, int level) : base(dba, level) { }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.GetNNFStatEnhancerAmountForLevel(level); }
    }

	public class AtlasOF_RADexterityEnhancer : RADexterityEnhancer
	{
		public override int MaxLevel => 9;
		public AtlasOF_RADexterityEnhancer(DbAbility dba, int level) : base(dba, level) { }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.GetNNFStatEnhancerAmountForLevel(level); }
    }

	public class AtlasOF_RAAcuityEnhancer : RAAcuityEnhancer
	{
		public override int MaxLevel => 9;
		public AtlasOF_RAAcuityEnhancer(DbAbility dba, int level) : base(dba, level) { }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.GetNNFStatEnhancerAmountForLevel(level); }
    }

	public class AtlasOF_RAMaxManaEnhancer : RAMaxManaEnhancer
	{
		public override int MaxLevel => 3;
		public AtlasOF_RAMaxManaEnhancer(DbAbility dba, int level) : base(dba, level) { }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.GetPropertyEnhancer3AmountForLevel(level); }
    }

	public class AtlasOF_RAMaxHealthEnhancer : RAMaxHealthEnhancer
	{
		public override int MaxLevel => 3;
		public AtlasOF_RAMaxHealthEnhancer(DbAbility dba, int level) : base(dba, level) { }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.GetPropertyEnhancer3AmountForLevel(level); }
        public override bool CheckRequirement(GamePlayer player) { return true; } // Override NF level 40 requirement.
    }
	
	// Tireless
	public class AtlasOF_RAEndRegenEnhancer : RAEndRegenEnhancer
	{
		public AtlasOF_RAEndRegenEnhancer(DbAbility dba, int level) : base(dba, level) { }
		
		public override int MaxLevel
		{
			get
			{
				return 2;
			}
		}
		public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetCommonUpgradeCostFor5LevelsRA(level); }

        public override int GetAmountForLevel(int level)
        {
            return level; // level 1 tireless = 1 endo, level 2 tireless = 2 endo
        }
		public override bool CheckRequirement(GamePlayer player) { return true; } // Override NF level 40 requirement.

		public override IList<string> DelveInfo { 			
			get
			{
				var delveInfoList = new List<string>();
				delveInfoList.Add(m_description);
                return delveInfoList;
			}
			
		}
	}
}