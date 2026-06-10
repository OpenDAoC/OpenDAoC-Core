using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    public class SequenceSpecialization : Specialization
    {
        private const int SequenceSpecializationId = 900001;
        private const int SequenceSpellLineId = 900002;
        private const int SequenceSpellIdBase = 190000;
        private readonly SpellLine _line;

        public SequenceSpecialization() : base("Doublebind", "Doublebind", 1, SequenceSpecializationId)
        {
            _line = new SpellLine("Doublebind", "Doublebind", SequenceSpellLineId, "Doublebind", false);
        }

        public override bool Trainable => false;

        public static bool HasVisibleSequences(GamePlayer player)
        {
            return player?.castingComponent?.CastSequences.Any(entry => entry.Value?.Spell1 != null) == true;
        }

        public override IDictionary<SpellLine, List<Skill>> GetLinesSpellsForLiving(GameLiving living)
        {
            Dictionary<SpellLine, List<Skill>> dict = new();

            if (living is not GamePlayer player || !HasVisibleSequences(player))
                return dict;

            List<Skill> skills = new();
            int level = 1;

            foreach (var binding in player.castingComponent.CastSequences
                         .Where(entry => entry.Value?.Spell1 != null)
                         .OrderBy(entry => entry.Key))
            {
                ushort icon = binding.Value.Spell1?.Icon ?? 1;
                string name = binding.Value.Spell2 != null
                    ? $"{binding.Value.Spell1.Name} / {binding.Value.Spell2.Name}"
                    : binding.Value.Spell1.Name;
                skills.Add(new SequenceSpell(name, SequenceSpellIdBase + binding.Key, icon, level++, binding.Key));
            }

            if (skills.Count > 0)
                dict.Add(_line, skills);

            return dict;
        }

        public override List<SpellLine> GetSpellLinesForLiving(GameLiving living)
        {
            if (living is not GamePlayer player || !HasVisibleSequences(player))
                return new List<SpellLine>();

            return new List<SpellLine>
            {
                _line
            };
        }
    }
}