using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Computes which downgraded spell tier the Level Downgrade (downlevel) effect should substitute
    /// for each spell a player currently has, given how far they're downlevel'd.
    /// Pulled out of DownLevelECSEffect so the core algorithm can be unit tested without a live
    /// GamePlayer/SkillBase/spell-line setup.
    /// </summary>
    public static class DownLevelSpellMappingPolicy
    {
        /// <summary>
        /// Fraction of the player's real level that a given spell line is trained to.
        /// Baseline lines (granted for free, not spec'd) are always treated as fully trained.
        /// </summary>
        public static double GetSpecLineMultiplier(bool isBaseLine, int specLineLevel, int characterLevel)
        {
            if (isBaseLine || characterLevel <= 0)
                return 1;

            return (double)specLineLevel / characterLevel;
        }

        /// <summary>
        /// The highest spell level allowed for a spell line at the target downlevel, given how
        /// trained that line currently is.
        /// </summary>
        /// <remarks>
        /// Rounds rather than floors: specLineLevel normally lags characterLevel by a level or two
        /// between a ding and the player's next visit to a trainer, so the multiplier dips slightly on
        /// every level-up even for a fully-trained line. Flooring made that dip immediately knock the
        /// previously-legal top tier out of range; rounding tolerates that lag while still trending the
        /// cap downward as the gap widens.
        /// </remarks>
        public static int GetMaxSpellLevel(double specLineMultiplier, int downLevelTo)
        {
            return (int)Math.Round(specLineMultiplier * downLevelTo, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Applies a "never regress from leveling alone" grace period to a spell line's downgrade cap.
        /// </summary>
        /// <remarks>
        /// specLineLevel lags characterLevel between a ding and the player's next trainer visit, so
        /// GetMaxSpellLevel's natural result can dip by more than rounding alone can smooth over
        /// (e.g. a fully-trained level 24 line drops to a 24/25 ratio after a single level-up, which
        /// is enough to knock an 18-target's cap from 18 down to 17). Once a downlevel session has
        /// granted access to a tier, gaining a level shouldn't take it away -- only actually retraining
        /// the line (raising specLineLevel enough to push the natural cap higher) should move the
        /// ceiling. <paramref name="previousHighWaterMark"/> should be null the first time a spell
        /// line is evaluated in a downlevel session (i.e. from OnStartEffect), and the returned value
        /// fed back in on every subsequent recalculation for that same line and session.
        /// </remarks>
        public static int ApplyHighWaterMark(int naturalMaxSpellLevel, int? previousHighWaterMark)
        {
            if (previousHighWaterMark.HasValue && previousHighWaterMark.Value > naturalMaxSpellLevel)
                return previousHighWaterMark.Value;

            return naturalMaxSpellLevel;
        }

        /// <summary>
        /// Maps every spell the player currently has in a line (at or below <paramref name="specLineLevel"/>)
        /// to the closest legal downgraded tier at or below <paramref name="maxSpellLevel"/>, grouped by
        /// ability (SpellType/Target/Group/IsAoE/IsInstantCast/HasSubSpell).
        /// </summary>
        /// <remarks>
        /// Groups are built from the player's current spells, not from the available (downgraded) ones:
        /// grouping by availability meant a group with zero spells under maxSpellLevel was skipped
        /// entirely, silently dropping the player's spell from the map instead of falling back to the
        /// closest legal tier. When a group genuinely has no tier at or below maxSpellLevel, its spells
        /// are left out of the mapping on purpose (there's nothing to downgrade to).
        ///
        /// A current spell whose own tier is already under the cap must retain that tier. Aligning the
        /// current and available lists by ordinal instead causes the first visible pet tiers to all map
        /// to the first pet when the downlevel cap removes only the highest tiers.
        /// </remarks>
        public static Dictionary<int, Spell> BuildSpellMapping(IEnumerable<Spell> allSpells, int specLineLevel, int maxSpellLevel)
        {
            var mapping = new Dictionary<int, Spell>();
            List<Spell> allSpellsList = allSpells as List<Spell> ?? allSpells.ToList();
            List<Spell> currentSpells = allSpellsList.Where(a => a.Level <= specLineLevel).ToList();

            var currentSpellGrps = currentSpells.GroupBy(item => new { item.SpellType, item.Target, item.Group, item.IsAoE, item.IsInstantCast, item.HasSubSpell });

            foreach (var grp in currentSpellGrps)
            {
                var grpCurrentSpells = grp.OrderBy(a => a.Level).ToList();
                var grpAvailableSpells = allSpellsList
                    .Where(a => a.SpellType == grp.Key.SpellType && a.Target == grp.Key.Target && a.Group == grp.Key.Group && a.IsAoE == grp.Key.IsAoE && a.IsInstantCast == grp.Key.IsInstantCast && a.HasSubSpell == grp.Key.HasSubSpell)
                    .Where(a => a.Level <= maxSpellLevel)
                    .OrderBy(a => a.Level)
                    .ToList();

                if (grpAvailableSpells.Count == 0)
                    continue;

                for (int i = 0; i < grpCurrentSpells.Count; i++)
                {
                    Spell currentSpell = grpCurrentSpells[i];
                    Spell downgradedSpell = null;

                    for (int availableIndex = 0; availableIndex < grpAvailableSpells.Count; availableIndex++)
                    {
                        Spell availableSpell = grpAvailableSpells[availableIndex];
                        if (availableSpell.Level > currentSpell.Level)
                            break;

                        downgradedSpell = availableSpell;
                    }

                    if (downgradedSpell != null)
                        mapping.TryAdd(currentSpell.ID, downgradedSpell);
                }
            }

            return mapping;
        }
    }
}
