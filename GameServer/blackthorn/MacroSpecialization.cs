using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public class MacroSpecialization : Specialization
    {
        SpellLine m_line = null;
        public MacroSpecialization(string keyname, string displayname, ushort icon) : base(keyname, displayname, icon)
        {
            m_line = new SpellLine("Sequence", "Sequence", "Sequence", false);
        }
        public override bool Trainable
        {
            get { return false; }
        }

        //GetLinesSpellsForLiving
        public override IDictionary<SpellLine, List<Skill>> GetLinesSpellsForLiving(GameLiving living)
        {
            Dictionary<SpellLine, List<Skill>> dict = new();
            if (living is BTPlayer player)
            {
                List<Skill> skills = player.SpellMacros.Select(A => A as Skill).ToList();
                dict.Add(m_line, skills);
            }
            return dict;

        }
        //GetSpellLinesForLiving
        public override List<SpellLine> GetSpellLinesForLiving(GameLiving living)
        {
            return new List<SpellLine>()
            {
                m_line
            };
        }
    }
}
