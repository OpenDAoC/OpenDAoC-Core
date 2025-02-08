using DOL.Database;

namespace DOL.GS.RealmAbilities
{
    public class BlackthornOF_AgileStrikes : RealmAbility
    {
        public BlackthornOF_AgileStrikes(DbAbility dba, int level) : base(dba, level) { }

        public override int MaxLevel { get { return 1; } }
        public override int CostForUpgrade(int level) { return 7; }
        public override bool CheckRequirement(GamePlayer player) { return true; }
    }
}