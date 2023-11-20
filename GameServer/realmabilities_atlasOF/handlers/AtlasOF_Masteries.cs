using System;
using DOL.Database;

namespace DOL.GS.RealmAbilities
{
	/// <summary>
	/// Mastery of Pain ability
	/// </summary>
	public class AtlasOF_MasteryOfPain : MasteryOfPain
	{
        public override int MaxLevel => 9;
        public AtlasOF_MasteryOfPain(DBAbility dba, int level) : base(dba, level) { }

        public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.DEX); }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperHighScaling(level); } 
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }

    /// <summary>
    /// Mastery of Parry ability
    /// </summary>
    public class AtlasOF_MasteryOfParrying : MasteryOfParrying
	{
        public override int MaxLevel => 9;
        public AtlasOF_MasteryOfParrying(DBAbility dba, int level) : base(dba, level) { }
        public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.DEX);  }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperMediumScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }

    /// <summary>
    /// Mastery of Blocking ability
    /// </summary>
    public class AtlasOF_MasteryOfBlocking : MasteryOfBlocking
    {
        public override int MaxLevel => 9;
        public AtlasOF_MasteryOfBlocking(DBAbility dba, int level) : base(dba, level) { }
        public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.DEX);  }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperMediumScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }

    /// <summary>
    /// Mastery of Healing ability
    /// </summary>
    public class AtlasOF_MasteryOfHealing : MasteryOfHealingAbility
    {
        public override int MaxLevel => 9;
        public AtlasOF_MasteryOfHealing(DBAbility dba, int level) : base(dba, level) { }
        public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.ACU);  }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperLowScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }

    /// <summary>
    /// Mastery of Arms ability
    /// </summary>
    public class AtlasOF_MasteryOfArms : RAPropertyEnhancer
    {
        public override int MaxLevel => 9;
        public AtlasOF_MasteryOfArms(DBAbility dba, int level) : base(dba, level, eProperty.MeleeSpeed) { }
        protected override string ValueUnit { get { return "%"; } }

        public override bool CheckRequirement(GamePlayer player, int level)
        { 
            // Atlas custom change - Friar pre-req is AugDex3 instead of a 100% useless AugStr3.
            if (player.CharacterClass.ID == (byte)eCharacterClass.Friar)
            {
                AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.DEX);
            }
            
            return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.STR);
        }

        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperLowScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }

    /// <summary>
    /// Mastery of Archery ability
    /// </summary>
    public class AtlasOF_MasteryOfArchery : RAPropertyEnhancer
    {
        public override int MaxLevel => 9;
        public AtlasOF_MasteryOfArchery(DBAbility dba, int level) : base(dba, level, eProperty.ArcherySpeed) { }
        protected override string ValueUnit { get { return "%"; } }
        public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.DEX);  }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperLowScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }

    /// <summary>
    /// Mastery of the Art ability
    /// </summary>
    public class AtlasOF_MasteryOfTheArt : RAPropertyEnhancer
    {
        public override int MaxLevel => 9;
        public AtlasOF_MasteryOfTheArt(DBAbility dba, int level) : base(dba, level, eProperty.CastingSpeed) { }
        protected override string ValueUnit { get { return "%"; } }
        public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.ACU);  }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperLowScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }

    /// <summary>
    /// Mastery of Magery ability
    /// </summary>
    public class AtlasOF_MasteryOfMagery : RAPropertyEnhancer
    {
        public override int MaxLevel => 9;
        public AtlasOF_MasteryOfMagery(DBAbility dba, int level) : base(dba, level, eProperty.SpellDamage) { }
        protected override string ValueUnit { get { return "%"; } }
        public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.ACU);  }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperLowScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }

    /// <summary>
    /// Mastery of the Arcane ability
    /// </summary>
    public class AtlasOF_MasteryOfTheArcane : RAPropertyEnhancer
    {
        public override int MaxLevel => 9;
        public AtlasOF_MasteryOfTheArcane(DBAbility dba, int level) : base(dba, level, eProperty.BuffEffectiveness) { }
        protected override string ValueUnit { get { return "%"; } }
        public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.ACU);  }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperHighScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }

    /// <summary>
    /// Mastery of Water ability. The best of all abilities.
    /// </summary>
    public class AtlasOF_MasteryOfWater : RAPropertyEnhancer
    {
        public override int MaxLevel => 9;
        public AtlasOF_MasteryOfWater(DBAbility dba, int level) : base(dba, level, eProperty.WaterSpeed) { }
        protected override string ValueUnit { get { return "%"; } }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperMediumScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }

    /// <summary>
    /// Dodger ability
    /// </summary>
    public class AtlasOF_Dodger : RAPropertyEnhancer
    {
        public override int MaxLevel => 9;
        public AtlasOF_Dodger(DBAbility dba, int level) : base(dba, level, eProperty.EvadeChance) { }
        protected override string ValueUnit { get { return "%"; } }
        public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.QUI);  }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperLowScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }

    /// <summary>
    /// Mastery of Stealth ability
    /// </summary>
    public class AtlasOF_MasteryOfStealth : MasteryOfStealthAbility
	{
        public override int MaxLevel => 9;
        public AtlasOF_MasteryOfStealth(DBAbility dba, int level) : base(dba, level) { }
        protected override string ValueUnit { get { return "%"; } }
        public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.QUI);  }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperMediumScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }
    
    /// <summary>
    /// Dualist's Reflexes ability
    /// </summary>
    public class AtlasOF_DualistsReflexes : RAPropertyEnhancer
    {
        public override int MaxLevel => 9;
        public AtlasOF_DualistsReflexes(DBAbility dba, int level) : base(dba, level, eProperty.OffhandDamageAndChance) { }
        protected override string ValueUnit { get { return "%"; } }
        public override bool CheckRequirement(GamePlayer player, int level) { return AtlasRAHelpers.HasBlackthornPrerequirements(player, level, eStat.DEX);  }
        public override int GetAmountForLevel(int level) { return AtlasRAHelpers.BlackthornMasteryHelperLowScaling(level); }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }
    
    /// <summary>
    /// Arrow Salvaging ability
    /// </summary>
    public class AtlasOF_ArrowSalvaging : RAPropertyEnhancer
    {
        public override int MaxLevel => 9;
        public AtlasOF_ArrowSalvaging(DBAbility dba, int level) : base(dba, level, eProperty.ArrowRecovery) { }
        protected override string ValueUnit { get { return "%"; } }
        public override bool CheckRequirement(GamePlayer player) { return true; }
        public override int GetAmountForLevel(int level) { return level * 10; }
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }
    }
}