using DOL.Database;
using DOL.GS.API;
using System;

namespace DOL.GS.RealmAbilities
{
    /// <summary>
    /// Toughness : Increases maximum hit points by a percentage of their health (not counting +hp items).
    /// See MaxHealthCalculator for the formula.
    /// </summary>
    public class AtlasOF_ToughnessAbility : RAPropertyEnhancer
    {
        public AtlasOF_ToughnessAbility(DbAbility dba, int level) : base(dba, level, eProperty.Of_Toughness) { }

        public override int MaxLevel => 9;

        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }

        public override int GetAmountForLevel(int level) 
        {
            return AtlasRAHelpers.BlackthornMasteryHelperMediumScaling(level);
        }

        public override void OnLevelChange(int oldLevel, int newLevel = 0)
        {
            SendUpdates(this.m_activeLiving);
            base.OnLevelChange(oldLevel, newLevel);
        }
    }
}
