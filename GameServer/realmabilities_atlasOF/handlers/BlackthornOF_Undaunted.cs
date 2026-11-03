using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS.RealmAbilities
{
    /// <summary>
    /// Undaunted - Passive ability that reduces the effectiveness of strength debuffs by 25%
    /// This includes all forms of strength debuffs including disease effects
    /// </summary>
    public class BlackthornOF_Undaunted : RealmAbility
    {
        public BlackthornOF_Undaunted(DbAbility dba, int level) : base(dba, level) { }

        public override int MaxLevel { get { return 1; } }
        public override int CostForUpgrade(int level) { return 7; }
        public override bool CheckRequirement(GamePlayer player) { return player.CharacterClass.ID == (int) eCharacterClass.Shadowblade; }

        /// <summary>
        /// Returns the strength debuff resistance percentage (25%)
        /// </summary>
        public static double GetStrengthDebuffResistance()
        {
            return 0.25; // 25% resistance
        }

        public override IList<string> DelveInfo
        {
            get
            {
                var delveInfoList = new List<string>();
                delveInfoList.Add("Undaunted");
                delveInfoList.Add("Passive ability that reduces the effectiveness of strength debuffs by 25%.");
                delveInfoList.Add("This includes all forms of strength debuffs including disease effects.");
                delveInfoList.Add("Cost: 7 realm points");
                return delveInfoList;
            }
        }
    }
}