using DOL.Database;
using System;
using System.Collections.Generic;

namespace DOL.GS
{
    public class MacroSpell : Spell
    {
        // Reusing catacomb spell tooltip IDs for macro spells.
        public static readonly IReadOnlyList<int> ValidTooltipIds = new int[]
        {
            14036, 14037, 14038, 14039, 14040, 14041, 14042,
            14045, 14046, 14047, 14048, 14049, 14050, 14051, 14052,
            14055, 14056, 14057, 14058,
        };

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
