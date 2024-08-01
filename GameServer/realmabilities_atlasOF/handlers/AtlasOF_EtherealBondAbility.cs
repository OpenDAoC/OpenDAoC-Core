using DOL.Database;

namespace DOL.GS.RealmAbilities
{
    /// <summary>
    /// Ethereal Bond : Increases maximum power by 3% per level of this ability.
    /// Pre-Requisits : Serenity lvl 2
    /// </summary>
    public class AtlasOF_EtherealBondAbility : RAPropertyEnhancer
    {
        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public AtlasOF_EtherealBondAbility(DbAbility dba, int level) : base(dba, level, eProperty.PowerPool) { }

        protected override string ValueUnit => "%";

        public override bool CheckRequirement(GamePlayer player) { return true;}

        public override int GetAmountForLevel(int level) {
            if (level < 1) return 0;

            switch (level)
            {
                case 1: return 15;
                case 2: return 25;
                case 3: return 40;
                case 4: return 55;
                case 5: return 75;
                case 6: return 100;
                case 7: return 130;
                case 8: return 165;
                case 9: return 200;
                default: return 15;
            }
        }
        
        public override int CostForUpgrade(int level) { return AtlasRAHelpers.GetCommonUpgradeCostFor5LevelsRA(level); }

        public override void Activate(GameLiving living, bool sendUpdates)
        {
            return AtlasRAHelpers.GetSerenityLevel(player) >= 2;
        }

        public override int GetAmountForLevel(int level)
        {
            return AtlasRAHelpers.GetPropertyEnhancer3AmountForLevel(level);
        }

        public override int CostForUpgrade(int level)
        {
            return AtlasRAHelpers.GetCommonUpgradeCostFor5LevelsRA(level);
        }
    }
}
