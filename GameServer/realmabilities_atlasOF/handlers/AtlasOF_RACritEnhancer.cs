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
    /// Spell crit chance %.
    /// </summary>
    public class AtlasOF_WildPowerAbility : WildPowerAbility
    {
        public override int MaxLevel => 9;
        public AtlasOF_WildPowerAbility(DbAbility dba, int level) : base(dba, level) { }
        public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.ACU); }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperHighScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }

    /// <summary>
    /// Heal crit chance %.
    /// </summary>
    public class AtlasOF_WildHealingAbility : WildHealingAbility
    {
        public override int MaxLevel => 9;
        public AtlasOF_WildHealingAbility(DbAbility dba, int level) : base(dba, level) { }
        public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.ACU); }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperHighScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }

    /// <summary>
    /// DoT & Debuff crit chance %.
    /// </summary>
         public class AtlasOF_WildArcanaAbility : RAPropertyEnhancer
         {
             public override int MaxLevel => 9;
             public AtlasOF_WildArcanaAbility(DbAbility dba, int level) : base(dba, level, eProperty.CriticalDebuffHitChance) { }
             public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.ACU); }
             public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperHighScaling(level); }
             public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
         }

    /// <summary>
    /// Pet crit chance %.
    /// </summary>
    public class AtlasOF_WildMinionAbility : RAPropertyEnhancer
    {
        public override int MaxLevel => 9;
        public AtlasOF_WildMinionAbility(DbAbility dba, int level) : base(dba, level, eProperty.Undefined) { }
        public override bool CheckRequirement(GamePlayer player, int level) {
            return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, player.CharacterClass.ID == (int)eCharacterClass.Hunter ? eStat.DEX : eStat.ACU);
        }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperHighScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }

    /// <summary>
    /// Archery crit chance %.
    /// </summary>
    public class AtlasOF_FalconsEye : RAPropertyEnhancer // We don't want to piggyback on the NF FalconsEye because it increases spell crit chance and not archery for some reason...
    {
        public override int MaxLevel => 9;
        public AtlasOF_FalconsEye(DbAbility dba, int level) : base(dba, level, eProperty.CriticalArcheryHitChance) { }
        public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.DEX); }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperHighScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }
}
