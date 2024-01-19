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
        public override void Delve(List<string> delve)
        {
            delve = new List<string>();
            delve.Add($"Using this macro will execute the following commands:\n");
            if (Macro != null && Macro.Command != null)
            {
                foreach (string cmd in Macro.Command.Split('\n'))
                {
                    delve.Add(cmd + "\n");
                }
            }
        }
    }
}
