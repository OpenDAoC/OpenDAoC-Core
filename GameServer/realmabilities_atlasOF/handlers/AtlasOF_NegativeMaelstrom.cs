using DOL.Database;
using System.Collections.Generic;

namespace DOL.GS.RealmAbilities
{

    public class AtlasOF_NegativeMaelstrom : NegativeMaelstromAbility
    {
        public AtlasOF_NegativeMaelstrom(DbAbility dba, int level) : base(dba, level) { }

        public override int MaxLevel { get { return 1; } }
        public override int CostForUpgrade(int level) { return 14; }
        public override int GetReUseDelay(int level) { return 1800; } // 30 mins
        public override bool CheckRequirement(GamePlayer player) { return player.Level >= 40; }
    }
}