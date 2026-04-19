using DOL.Database;
using System;

namespace DOL.GS
{
    public  class MacroSpell : Spell
    {
        public MacroSpell(string name, int spellId, ushort icon, int level, int tooltipId, eSpellType type)
            :base(name, spellId, icon, level, tooltipId, type)
        {
            CustomParamsDictionary = [];
        }

        public DBMacro Macro
        {
            get;
            set;
        }
    }
}
