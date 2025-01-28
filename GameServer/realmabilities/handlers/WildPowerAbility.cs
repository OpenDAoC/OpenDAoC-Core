/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */
using System;
using DOL.Database;

namespace DOL.GS.RealmAbilities
{
	/// <summary>
	/// Wild power ability, critical hit chance bonus to damage spells (SpellHandler checks for it)
	/// </summary>
	public class WildPowerAbility : RAPropertyEnhancer
	{

		public WildPowerAbility(DbAbility dba, int level)
			: base(dba, level, eProperty.CriticalSpellHitChance)
		{
		}

		protected override string ValueUnit { get { return "%"; } }

		public override int GetAmountForLevel(int level)
		{

            {
                if (level < 1) return 0;
                return AtlasRAHelpers.BlackthornMasteryHelperHighScaling(level);
            };

            // Old RA scaling
			/*
            if (level < 1) return 0;
            return level switch
            {
                1 => 5,
                2 => 10,
                3 => 15,
                4 => 20,
                5 => 25,
                _ => 25
            };
			*/
        }
	}


	/// <summary>
	/// Mastery of Magery ability, adds to effectivenes of damage spells
	/// </summary>
	public class MasteryOfMageryAbility : RAPropertyEnhancer
	{
		public MasteryOfMageryAbility(DbAbility dba, int level)
			: base(dba, level, eProperty.SpellDamage)
		{
		}

		protected override string ValueUnit { get { return "%"; } }

		public override int GetAmountForLevel(int level)
		{
			if (level < 1) return 0;
			return AtlasRAHelpers.BlackthornMasteryHelperLowScaling(level);
		}
	}


	/// <summary>
	/// Wild healing ability, critical heal chance bonus to heal spells (SpellHandler checks for it)
	/// </summary>
	public class WildHealingAbility : RAPropertyEnhancer
	{
		public WildHealingAbility(DbAbility dba, int level)
			: base(dba, level, eProperty.CriticalHealHitChance)
		{
		}

		protected override string ValueUnit { get { return "%"; } }

		public override int GetAmountForLevel(int level)
		{
            
            {
                if (level < 1) return 0;
                return AtlasRAHelpers.BlackthornMasteryHelperHighScaling(level);
            };

           // Old RA scaling
			/*
			if (level < 1) return 0;
            return level switch
            {
                1 => 5,
                2 => 10,
                3 => 15,
                4 => 20,
                5 => 25,
                _ => 25
            };
			*/ 
        }
	}

	/// <summary>
	/// Mastery of healing ability, adds to heal spells (SpellHandler checks for it)
	/// </summary>
	public class MasteryOfHealingAbility : RAPropertyEnhancer
	{
		public MasteryOfHealingAbility(DbAbility dba, int level)
			: base(dba, level, eProperty.HealingEffectiveness)
		{
		}

		protected override string ValueUnit { get { return "%"; } }

		public override int GetAmountForLevel(int level)
		{
			if (level < 1) return 0;
			return AtlasRAHelpers.BlackthornMasteryHelperLowScaling(level); 
		}
	}

	/// <summary>
	/// Mastery of focus ability, adds to spell-level for resist bonus (SpellHandler checks for it)
	/// </summary>
	public class MasteryOfFocusAbility : RAPropertyEnhancer
	{
		public MasteryOfFocusAbility(DbAbility dba, int level) : base(dba, level, eProperty.SpellLevel) { }

        public override int MaxLevel => 9;
		public override int GetAmountForLevel(int level)
        {
            if (level < 1) return 0;
            return level switch
            {
                1 => 5,
                2 => 9,
                3 => 13,
                4 => 17,
                5 => 21,
                6 => 25,
                7 => 29,
                8 => 33,
                9 => 37,
                _ => 37
            };
        }
        
        public override int CostForUpgrade(int level) 
        { 
            switch (level)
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

		public override bool CheckRequirement(GamePlayer player)
		{
			return player.Level >= 40;
		}
	}
}
