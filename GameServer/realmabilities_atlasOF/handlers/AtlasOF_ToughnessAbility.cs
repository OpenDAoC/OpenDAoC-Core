using DOL.Database;

namespace DOL.GS.RealmAbilities
{
    /// <summary>
    /// Toughness : Increases maximum hit points by the listed amount.
    /// </summary>
    public class AtlasOF_ToughnessAbility : RAPropertyEnhancer
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public AtlasOF_ToughnessAbility(DbAbility dba, int level) : base(dba, level, eProperty.MaxHealth) { }

        public override int MaxLevel => 9;

        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetNNFUpgradeCostFor9LevelRA(level); }

        public override int GetAmountForLevel(int level) {
            if (level < 1) return 0;

            switch (level)
            {
                case 1: return 50;
                case 2: return 100;
                case 3: return 150;
                case 4: return 200;
                case 5: return 250;
                case 6: return 300;
                case 7: return 350;
                case 8: return 400;
                case 9: return 450;
                default: return 450;
            }
        }

        public override void OnLevelChange(int oldLevel, int newLevel = 0)
        {
            SendUpdates(this.m_activeLiving);
            base.OnLevelChange(oldLevel, newLevel);
        }
    }
}
