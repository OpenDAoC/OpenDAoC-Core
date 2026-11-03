using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// Carries the spells realm standing bonuses grant: the three summons of
    /// <see cref="EStandingBonus.SummonNpc"/> and the remote scout report of
    /// <see cref="EStandingBonus.Bannerlord"/>. It is not trainable and holds nothing until the
    /// player's realm standing grants one of them, so the line appears in the spell list the moment
    /// such a bonus is picked and goes away again if it is traded off.
    /// </summary>
    public class RealmStandingSpecialization : Specialization
    {
        private const int RealmStandingSpecializationId = 900005;
        private const int RealmStandingSpellLineId = 900006;

        public const int SummonMerchantSpellId = 3200001;
        public const int SummonVaultKeeperSpellId = 3200002;
        public const int SummonAccountVaultKeeperSpellId = 3200003;

        private static readonly int[] SummonSpellIds = [SummonMerchantSpellId, SummonVaultKeeperSpellId, SummonAccountVaultKeeperSpellId];

        // The client addresses a list spell by its line index and its level, and the server resolves
        // the cast the same way in UseSpellHandler. Each spell keeps a level of its own whatever else
        // the player holds, so a quickbar slot never ends up casting a different spell after a bonus
        // is picked or dropped, and the scout report keeps its slot when an oath swaps it for the
        // instant one.
        private const int ScoutReportLevel = 4;

        private readonly SpellLine _line;

        public RealmStandingSpecialization() : base("RealmStanding", "Realm Standing", 1, RealmStandingSpecializationId)
        {
            _line = new SpellLine("RealmStanding", "Realm Standing", RealmStandingSpellLineId, "Realm Standing", false);
        }

        public override bool Trainable => false;

        private static bool HasSummons(GamePlayer player)
        {
            return RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.SummonNpc, value: out _);
        }

        private static bool IsUnlocked(GameLiving living)
        {
            return living is GamePlayer player && (HasSummons(player) || BannerlordPolicy.HasBonus(player));
        }

        public override IDictionary<SpellLine, List<Skill>> GetLinesSpellsForLiving(GameLiving living)
        {
            Dictionary<SpellLine, List<Skill>> dict = new();

            if (living is not GamePlayer player)
                return dict;

            List<Skill> skills = new(SummonSpellIds.Length + 1);

            if (HasSummons(player))
            {
                for (int index = 0; index < SummonSpellIds.Length; index++)
                    AddLeveled(skills: skills, spellId: SummonSpellIds[index], level: index + 1);
            }

            if (BannerlordPolicy.HasBonus(player))
                AddLeveled(skills: skills, spellId: BannerlordPolicy.GetScoutReportSpellId(player), level: ScoutReportLevel);

            if (skills.Count > 0)
                dict.Add(_line, skills);

            return dict;
        }

        /// <summary>
        /// Spells loaded from the database all come back at level 1, so each one is cloned at the
        /// level it is addressed by on this line.
        /// </summary>
        private static void AddLeveled(List<Skill> skills, int spellId, int level)
        {
            Spell spell = SkillBase.GetSpellByID(spellId);

            if (spell == null)
                return;

            Spell leveled = (Spell) spell.Clone();
            leveled.Level = level;
            skills.Add(leveled);
        }

        public override List<SpellLine> GetSpellLinesForLiving(GameLiving living)
        {
            return IsUnlocked(living) ? [_line] : [];
        }
    }
}
