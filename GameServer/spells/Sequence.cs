using DOL.GS.PacketHandler;
using System.Collections.Generic;

namespace DOL.GS.Spells
{
    [SpellHandlerAttribute(eSpellType.Sequence)]
    public class Sequence : SpellHandler
    {
        public Sequence(GameLiving caster, Spell spell, SpellLine spellLine) : base(caster, spell, spellLine)
        {
        }

        public override bool CanCastWhileSitting => true;

        public override int PowerCost(GameLiving target) => 0;

        public override int CalculateEnduranceCost() => 0;

        public override IList<string> DelveInfo
        {
            get
            {
                List<string> delveInfo = new(GetDelveInfo(this, Spell, Caster));

                if (Caster is not GamePlayer player || Spell is not SequenceSpell sequenceSpell)
                {
                    return delveInfo;
                }

                delveInfo.Add(" ");
                delveInfo.Add($"Sequence Slot: {sequenceSpell.SequenceNumber}");

                if (!player.castingComponent.CastSequences.TryGetValue(sequenceSpell.SequenceNumber, out DoublebindEntry entry)
                    || entry == null
                    || entry.Spell1 == null)
                {
                    delveInfo.Add("No spells are currently bound to this doublebind.");
                    return delveInfo;
                }

                delveInfo.Add("Contains:");

                if (entry.Spell1 != null)
                {
                    string name = entry.Line1 != null ? $"{entry.Spell1.Name} ({entry.Line1.Name})" : entry.Spell1.Name;
                    delveInfo.Add($"1. {name}");
                }

                if (entry.Spell2 != null)
                {
                    string name = entry.Line2 != null ? $"{entry.Spell2.Name} ({entry.Line2.Name})" : entry.Spell2.Name;
                    delveInfo.Add($"2. {name}");
                }

                return delveInfo;
            }
        }
        public override string ShortDescription
        {
            get
            {
                if (Spell is not SequenceSpell sequenceSpell)
                {
                    return "Invalid";
                }
                if (Caster is GamePlayer player && player.castingComponent != null)
                {
                    if (!player.castingComponent.CastSequences.TryGetValue(sequenceSpell.SequenceNumber, out var entry) || entry == null)
                        return "Doublebind not found";

                    string txt = "Doublebind:\n";
                    if (entry.Spell1 != null) txt += $"{entry.Spell1.Name}\n";
                    if (entry.Spell2 != null) txt += $"{entry.Spell2.Name}\n";
                    return txt;
                }

                return $"No tooltip info";
            }
        }

        public override bool StartSpell(GameLiving target)
        {
            if (Caster is not GamePlayer player)
                return true;

            if (Spell is not SequenceSpell sequenceSpell)
            {
                player.Out.SendMessage("That sequence spell is invalid.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return true;
            }

            player.castingComponent.CastDoublebind(sequenceSpell.SequenceNumber);
            return true;
        }
    }
}