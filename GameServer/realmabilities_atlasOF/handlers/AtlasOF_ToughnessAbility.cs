using DOL.Database;

namespace DOL.GS.RealmAbilities
{
    /// <summary>
    /// Toughness : Increases maximum hit points by 3% per level of this ability.
    /// </summary>
    public class AtlasOF_ToughnessAbility : RAPropertyEnhancer
    {
        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public AtlasOF_ToughnessAbility(DbAbility dba, int level) : base(dba, level, eProperty.Of_Toughness) { }

        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }

        public override int GetAmountForLevel(int level) {
            if (level < 1) return 0;

            switch (level)
            {
                case 1: return 25;
                case 2: return 50;
                case 3: return 75;
                case 4: return 100;
                case 5: return 150;
                case 6: return 200;
                case 7: return 250;
                case 8: return 325;
                case 9: return 400;
                default: return 15;
            }
        }

        public override void OnLevelChange(int oldLevel, int newLevel = 0)
        {
            SendUpdates(this.m_activeLiving);
            base.OnLevelChange(oldLevel, newLevel);
        }
    }
}
