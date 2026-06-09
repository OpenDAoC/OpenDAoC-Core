using System.Collections.Generic;

namespace DOL.GS
{
    public class SequenceSpell : Spell
    {
        public SequenceSpell(string name, int spellId, ushort icon, int level, int sequenceNumber)
            : base(name, spellId, icon, level, MacroSpell.ValidTooltipIds[sequenceNumber], eSpellType.Sequence)
        {
            SequenceNumber = sequenceNumber;
            CustomParamsDictionary = new Dictionary<string, object>();
        }

        public int SequenceNumber { get; }
    }
}