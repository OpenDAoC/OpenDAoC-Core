using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// Carries the three realm standing summons. It is not trainable and holds nothing until the
    /// player's realm standing grants <see cref="EStandingBonus.SummonNpc"/>, so the line appears in
    /// the spell list the moment the bonus is picked and goes away again if it is traded off.
    /// </summary>
    public class StandingSummonSpecialization : Specialization
    {
        private const int StandingSummonSpecializationId = 900005;
        private const int StandingSummonSpellLineId = 900006;

        public const int SummonMerchantSpellId = 3200001;
        public const int SummonVaultKeeperSpellId = 3200002;
        public const int SummonAccountVaultKeeperSpellId = 3200003;

        private static readonly int[] SpellIds = [SummonMerchantSpellId, SummonVaultKeeperSpellId, SummonAccountVaultKeeperSpellId];

        private readonly SpellLine _line;

        public StandingSummonSpecialization() : base("RealmStanding", "Realm Standing", 1, StandingSummonSpecializationId)
        {
            _line = new SpellLine("RealmStanding", "Realm Standing", StandingSummonSpellLineId, "Realm Standing", false);
        }

        public override bool Trainable => false;

        private static bool IsUnlocked(GameLiving living)
        {
            return living is GamePlayer player
                && RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.SummonNpc, value: out _);
        }

        public override IDictionary<SpellLine, List<Skill>> GetLinesSpellsForLiving(GameLiving living)
        {
            Dictionary<SpellLine, List<Skill>> dict = new();

            if (!IsUnlocked(living))
                return dict;

            List<Skill> skills = new(SpellIds.Length);

            for (int index = 0; index < SpellIds.Length; index++)
            {
                Spell spell = SkillBase.GetSpellByID(SpellIds[index]);

                if (spell == null)
                    continue;

                // The client addresses a list spell by its line index and its level, and the server
                // resolves the cast the same way in UseSpellHandler. Spells loaded from the database
                // all come back at level 1, so without a level of its own every spell on this line
                // would cast the first one. Macros number themselves for the same reason.
                Spell leveled = (Spell) spell.Clone();
                leveled.Level = index + 1;
                skills.Add(leveled);
            }

            if (skills.Count > 0)
                dict.Add(_line, skills);

            return dict;
        }

        public override List<SpellLine> GetSpellLinesForLiving(GameLiving living)
        {
            return IsUnlocked(living) ? [_line] : [];
        }
    }
}
