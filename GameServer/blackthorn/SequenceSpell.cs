using System;
using System.Collections.Generic;
namespace DOL.GS
{
    public class SequenceSpell : Spell
    {
        //We're stealing catacomb spell tooltip ids  
        static List<int> validTooltipIds = new List<int>()
        {
            14036,
            14037,
            14038,
            14039,
            14040,
            14041,
            14042,

            14045,
            14046,
            14047,
            14048,
            14049,
            14050,
            14051,
            14052,
            14055,
            14056,
            14057,
            14058,
        };
        public SequenceSpell(string name, int spellId, ushort icon, int level, int sequenceNumber)
            : base(name, spellId, icon, level, validTooltipIds[sequenceNumber], eSpellType.Sequence)
        {
            SequenceNumber = sequenceNumber;
            this.CustomParamsDictionary = new System.Collections.Generic.Dictionary<string, object>();
        }

        public int SequenceNumber { get; }
    }
}