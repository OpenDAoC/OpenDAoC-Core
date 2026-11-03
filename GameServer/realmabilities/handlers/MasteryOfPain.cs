using DOL.Database;

namespace DOL.GS.RealmAbilities
{
	/// <summary>
	/// Mastery of Pain ability
	/// </summary>
	public class MasteryOfPain : RAPropertyEnhancer
	{
		public MasteryOfPain(DbAbility dba, int level)
			: base(dba, level, new eProperty[] { eProperty.CriticalMeleeHitChance })
		{
		}

		protected override string ValueUnit { get { return "%"; } }

        public override int GetAmountForLevel(int level)
        {

            {
                if (level < 1) return 0;
                return AtlasRAHelpers.BlackthornMasteryHelperHighScaling(level);
            };

            // Old scaling, not used on BT
            /*
			else
			{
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
			*/
        }
	}

	/// <summary>
	/// Mastery of Parry ability
	/// </summary>
	public class MasteryOfParrying : RAPropertyEnhancer
	{
		public MasteryOfParrying(DbAbility dba, int level)
			: base(dba, level, eProperty.ParryChance)
		{
		}

		protected override string ValueUnit { get { return "%"; } }

        public override int GetAmountForLevel(int level)
        {

            {
                if (level < 1) return 0;
                return AtlasRAHelpers.BlackthornMasteryHelperMediumScaling(level);
            };

			//Old scaling, not used on BT
            /*
			else
			{
				switch (level)
				{
						case 1: return 3;
						case 2: return 6;
						case 3: return 9;
						case 4: return 12;
						case 5: return 15;
						default: return 15;
				}
			}
			*/
        }
	}

	/// <summary>
	/// Mastery of Blocking ability
	/// </summary>
	public class MasteryOfBlocking : RAPropertyEnhancer
	{
		public MasteryOfBlocking(DbAbility dba, int level)
			: base(dba, level, eProperty.BlockChance)
		{
		}

		protected override string ValueUnit { get { return "%"; } }

        public override int GetAmountForLevel(int level)
        {

            {
                if (level < 1) return 0;
                return AtlasRAHelpers.BlackthornMasteryHelperMediumScaling(level);
            };


		//Old scaling, not used on BT
		/*
            else
			{
				switch (level)
				{
						case 1: return 3;
						case 2: return 6;
						case 3: return 9;
						case 4: return 12;
						case 5: return 15;
						default: return 15;
				}
			}
		*/
		}
	}
}
