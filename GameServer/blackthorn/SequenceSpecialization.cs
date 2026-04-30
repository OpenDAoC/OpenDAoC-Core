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

        public SequenceSpecialization() : base("Sequence", "Sequence", 1, SequenceSpecializationId)
        {
            _line = new SpellLine("Sequence", "Sequence", SequenceSpellLineId, "Sequence", true);
        }

        public override bool Trainable => false;

        public static bool HasVisibleSequences(GamePlayer player)
        {
            return player?.castingComponent?.CastSequences.Any(entry => entry.Value?.Count > 0) == true;
        }

        public override IDictionary<SpellLine, List<Skill>> GetLinesSpellsForLiving(GameLiving living)
        {
            Dictionary<SpellLine, List<Skill>> dict = new();

            if (living is not GamePlayer player || !HasVisibleSequences(player))
                return dict;

            List<Skill> skills = new();
            int level = 1;

            foreach (var binding in player.castingComponent.CastSequences
                         .Where(entry => entry.Value?.Count > 0)
                         .OrderBy(entry => entry.Key))
            {
                var firstSkill = binding.Value[0].Item1;
                ushort icon = firstSkill?.Icon ?? 1;
                skills.Add(new SequenceSpell($"Sequence {binding.Key}", SequenceSpellIdBase + binding.Key, icon, level++, binding.Key));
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