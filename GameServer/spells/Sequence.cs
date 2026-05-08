using DOL.GS.PacketHandler;
using Google.Api;
using System;
using System.Linq;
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

                if (!player.castingComponent.CastSequences.TryGetValue(sequenceSpell.SequenceNumber, out List<System.Tuple<Skill, Skill>> sequence)
                    || sequence == null
                    || sequence.Count == 0)
                {
                    delveInfo.Add("No skills are currently bound to this sequence.");
                    return delveInfo;
                }

                delveInfo.Add("Contains:");

                for (int i = 0; i < sequence.Count; i++)
                {
                    System.Tuple<Skill, Skill> entry = sequence[i];
                    if (entry?.Item1 == null)
                    {
                        continue;
                    }

                    string skillName = entry.Item1.Name;
                    if (entry.Item1 is Spell && entry.Item2 is SpellLine spellLine && !string.IsNullOrWhiteSpace(spellLine.Name))
                    {
                        skillName = $"{skillName} ({spellLine.Name})";
                    }

                    delveInfo.Add($"{i + 1}. {skillName}");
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
                    var sequence = player.castingComponent.CastSequences[sequenceSpell.SequenceNumber];
                    if (sequence == null)
                    {
                        return $"Sequence not found";
                    } 
                    string txt = "Sequence:\n";
                    foreach(var binding in sequence)
                    { 
                        txt += $"{binding.Item1.Name}\n";
                        
                    }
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

            player.castingComponent.CastSequence(sequenceSpell.SequenceNumber);
            return true;
        }
    }
}