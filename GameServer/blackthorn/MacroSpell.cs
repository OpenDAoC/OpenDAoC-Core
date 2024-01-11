using DOL.Database;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public  class MacroSpell : Spell
    {
        public MacroSpell(string name, int spellId, ushort icon, int level, int tooltipId, eSpellType type)
            :base(name, spellId, icon, level, tooltipId, type)
        {
        }

        public DBMacro Macro
        {
            get;
            set;
        }
    }
}
