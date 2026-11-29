using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DOL.GS.Commands;
using DOL.GS.ServerProperties;
using DOL.GS.Styles;

namespace DOL.GS
{
    /// <summary>
    /// [BT] In Thidranki and the Old Frontiers a bolstered player gets the styles and spells of every
    /// spec at its projected level (the same projection <see cref="GamePlayer.GetModifiedSpecLevel"/>
    /// uses), listed in the skill list and spellbook like trained ones. Spells used to be swapped
    /// for stronger versions behind the original names; melee got nothing. The extra skills are
    /// appended to the skill list, so the normal quickbars stay valid, and the launcher swaps in a
    /// separate set of bolster quickbars for them (<see cref="BolsterQuickbarService"/>).
    /// </summary>
    public static class BolsterSkills
    {
        // Players whose Thidranki/Old Frontiers bolster effect is running. Bolster type alone follows the
        // region, which still reads Thidranki while the effect is being removed there.
        private static readonly ConditionalWeakTable<GamePlayer, object> Live = new();

        // Set while GetHybridSpellRenames lists a spec as trained (0) or as bolstered (the live level).
        [ThreadStatic] private static int? _listGrantOverride;

        // Projections held through a level-up (HoldProjectionOnLevelUp).
        private static readonly ConditionalWeakTable<GamePlayer, HeldProjection> Held = new();

        private sealed record HeldProjection(int PlayerLevel, int BolsterLevel, Dictionary<string, (int SpecLevel, int Projected)> Specs);

        public static void SetLive(GamePlayer player, bool live)
        {
            if (player == null)
                return;
            Held.Remove(player);
            if (live)
                Live.AddOrUpdate(player, null);
            else
                Live.Remove(player);
        }

        /// <summary>
        /// Levelling up lowers every projection (bolster x spec / level) until the new points are trained,
        /// which dropped the higher granted spells and styles off the bolster quickbars. For the new level
        /// each spec keeps the projection it had before, as long as it is not trained lower (a respec or
        /// spec swap) and the bolster stays; training only raises it. A second level-up without
        /// training holds from the previous level's untrained projection, so the grace is one level.
        /// Returns how many specs are held.
        /// </summary>
        public static int HoldProjectionOnLevelUp(GamePlayer player, int previousLevel)
        {
            if (player == null)
                return 0;

            Held.Remove(player);
            int live = GetLiveGrantLevel(player);
            if (live <= 0 || previousLevel <= 0 || previousLevel >= player.Level)
                return 0;

            var specs = new Dictionary<string, (int SpecLevel, int Projected)>(StringComparer.OrdinalIgnoreCase);
            foreach (Specialization spec in player.GetSpecList())
            {
                if (!spec.Trainable || spec.Level <= 0)
                    continue;

                int before = ProjectSpecLevel(spec.Level, previousLevel, live);
                if (before > ProjectSpecLevel(spec.Level, player.Level, live))
                    specs[spec.KeyName] = (spec.Level, before);
            }

            if (specs.Count > 0)
                Held.AddOrUpdate(player, new HeldProjection(player.Level, live, specs));
            return specs.Count;
        }

        /// <summary>The projection held for this spec at this bolster level, or 0.</summary>
        public static int GetHeldSpecLevel(GamePlayer player, string specKey, int specLevel, int bolsterLevel)
        {
            if (player == null || string.IsNullOrEmpty(specKey) || !Held.TryGetValue(player, out HeldProjection held))
                return 0;
            if (held.PlayerLevel != player.Level || held.BolsterLevel != bolsterLevel)
                return 0;
            return held.Specs.TryGetValue(specKey, out var hold) && specLevel >= hold.SpecLevel ? hold.Projected : 0;
        }

        /// <summary>The projected spec level including a level-up hold, never below the trained one.</summary>
        public static int ProjectSpecLevel(GamePlayer player, string specKey, int specLevel, int bolsterLevel)
        {
            int projected = ProjectSpecLevel(specLevel, player.Level, bolsterLevel);
            return Math.Max(projected, GetHeldSpecLevel(player, specKey, specLevel, bolsterLevel));
        }

        /// <summary>
        /// The bolster level styles are granted at right now, or 0. A live Thidranki/Old Frontiers bolster
        /// counts once the launcher has loaded its bars (<see cref="BolsterQuickbarService.IsAwaitingBolsterBars"/>),
        /// and so does a bolster quickbar profile the launcher has not yet swapped back: until
        /// it does, the bars on screen still point at the granted styles, which must keep their skill
        /// list positions. Those retained styles cannot be used (<see cref="CanUse"/>).
        /// </summary>
        public static int GetGrantLevel(GamePlayer player)
        {
            if (player == null || !Properties.BOLSTER_GRANTS_SKILLS)
                return 0;

            int level = GetLiveGrantLevel(player);
            if (_listGrantOverride.HasValue)
                return level > 0 ? _listGrantOverride.Value : 0;
            if (level > 0)
                return player is BTPlayer awaiting && BolsterQuickbarService.IsAwaitingBolsterBars(awaiting) ? 0 : level;

            if (player is BTPlayer btPlayer)
            {
                int retained = BolsterQuickbarService.GetBolsterLevelOfSlot(BolsterQuickbarService.GetLoadedBolsterSlot(btPlayer));
                if (retained > player.Level)
                    return retained;
            }

            return 0;
        }

        /// <summary>The bolster level of a Thidranki or Old Frontiers bolster that lifts the player, or 0.</summary>
        public static int GetLiveGrantLevel(GamePlayer player)
        {
            if (player == null || !Properties.BOLSTER_GRANTS_SKILLS || !Live.TryGetValue(player, out _))
                return 0;

            EBolsterType type = player.BolsterType;
            if (type != EBolsterType.Thidranki && type != EBolsterType.OldFrontiers)
                return 0;

            int bolsterLevel = player.BolsterLevel;
            return bolsterLevel > player.Level ? bolsterLevel : 0;
        }

        /// <summary>The projected spec level, never below the trained one.</summary>
        public static int ProjectSpecLevel(int specLevel, int playerLevel, int bolsterLevel)
        {
            if (specLevel <= 0 || playerLevel <= 0 || bolsterLevel <= playerLevel)
                return specLevel;

            int projected = (int)(bolsterLevel * ((double)specLevel / playerLevel));
            return Math.Max(specLevel, projected);
        }

        /// <summary>The spec level a trainable spec's styles are listed at.</summary>
        public static int GetStyleSpecLevel(GameLiving living, Specialization spec, int specLevel)
        {
            if (living is not GamePlayer player || spec == null || !spec.Trainable)
                return specLevel;

            int grantLevel = GetGrantLevel(player);
            return grantLevel > 0 ? ProjectSpecLevel(player, spec.KeyName, specLevel, grantLevel) : specLevel;
        }

        /// <summary>
        /// The level a spell line lists its spells up to. Baseline lines run at the player's level, so they
        /// project to the bolster level; spec lines project like any spec.
        /// </summary>
        public static int GetSpellListLevel(GameLiving living, SpellLine line)
        {
            if (living is not GamePlayer player || line == null || !ListsSpells(player))
                return line?.Level ?? 0;

            int grantLevel = GetGrantLevel(player);
            if (grantLevel <= 0)
                return line.Level;
            return line.IsBaseLine
                ? ProjectSpecLevel(line.Level, player.Level, grantLevel)
                : ProjectSpecLevel(player, line.Spec, line.Level, grantLevel);
        }

        /// <summary>
        /// Whether bolster lists the projected spells for this player. Bots keep the swap behind the
        /// original names (<see cref="GamePlayer.BolsterSpellMap"/>): they pick spells from their own
        /// catalog, cached for minutes, and have no spellbook or quickbars to show.
        /// </summary>
        public static bool ListsSpells(GamePlayer player)
        {
            return player is not FakePlayer && GetGrantLevel(player) > 0;
        }

        /// <summary>
        /// Trained hybrid spell name -> the spell the live bolster lists in its place. A hybrid line lists
        /// the best spell of each kind, so on bolstered bars copied from the normal ones the trained names
        /// are missing from the list; the launcher renames them when it makes that copy.
        /// </summary>
        public static Dictionary<string, string> GetHybridSpellRenames(GamePlayer player)
        {
            var renames = new Dictionary<string, string>(StringComparer.Ordinal);
            int live = GetLiveGrantLevel(player);
            if (live <= 0 || player is FakePlayer)
                return renames;

            foreach (Specialization spec in player.GetSpecList())
            {
                if (!spec.HybridSpellList)
                    continue;

                IDictionary<SpellLine, List<Skill>> trained, bolstered;
                int? previous = _listGrantOverride;
                try
                {
                    _listGrantOverride = 0;
                    trained = spec.GetLinesSpellsForLiving(player);
                    _listGrantOverride = live;
                    bolstered = spec.GetLinesSpellsForLiving(player);
                }
                finally
                {
                    _listGrantOverride = previous;
                }

                foreach ((SpellLine line, List<Skill> skills) in trained)
                {
                    List<Skill> upgraded = bolstered.FirstOrDefault(x => x.Key.KeyName == line.KeyName).Value;
                    if (upgraded == null)
                        continue;

                    var better = upgraded.OfType<Spell>().GroupBy(HybridKind).ToDictionary(x => x.Key, x => x.OrderByDescending(s => s.Level).ToList());
                    foreach (IGrouping<object, Spell> kind in skills.OfType<Spell>().GroupBy(HybridKind))
                    {
                        if (!better.TryGetValue(kind.Key, out List<Spell> replacements))
                            continue;

                        // A line listing two versions of a kind pairs them strongest first.
                        int i = 0;
                        foreach (Spell spell in kind.OrderByDescending(s => s.Level))
                        {
                            if (i < replacements.Count && replacements[i].Name != spell.Name)
                                renames.TryAdd(spell.Name, replacements[i].Name);
                            i++;
                        }
                    }
                }
            }

            return renames;
        }

        // The kind a hybrid line lists one best spell of (LiveSpellHybridSpecialization).
        private static object HybridKind(Spell spell)
        {
            return spell.Group != 0
                ? spell.Group
                : (spell.SpellType, spell.Target, spell.IsAoE, spell.IsInstantCast, spell.HasSubSpell);
        }

        /// <summary>The line level the player has actually earned: their level for baseline, else the spec.</summary>
        private static int GetEarnedLineLevel(GamePlayer player, SpellLine line, out bool known)
        {
            known = false;
            if (line.IsBaseLine)
            {
                known = true;
                return player.Level;
            }

            Specialization spec = string.IsNullOrEmpty(line.Spec) ? null : player.GetSpecializationByName(line.Spec);
            if (spec == null || !spec.Trainable)
                return 0;

            known = true;
            return spec.Level;
        }

        /// <summary>Whether the spell is above what the player has earned in its line.</summary>
        public static bool IsGranted(GamePlayer player, Spell spell, SpellLine line)
        {
            if (player == null || spell == null || line == null || player is FakePlayer)
                return false;

            int earned = GetEarnedLineLevel(player, line, out bool known);
            return known && spell.Level > earned;
        }

        /// <summary>A granted spell only casts while the bolster that grants it is live.</summary>
        public static bool CanCast(GamePlayer player, Spell spell, SpellLine line)
        {
            if (!IsGranted(player, spell, line))
                return true;

            int live = GetLiveGrantLevel(player);
            if (live <= 0)
                return false;

            int earned = GetEarnedLineLevel(player, line, out _);
            return spell.Level <= (line.IsBaseLine
                ? ProjectSpecLevel(earned, player.Level, live)
                : ProjectSpecLevel(player, line.Spec, earned, live));
        }

        /// <summary>
        /// The trained spec level that unlocks a skill needing <paramref name="requirement"/> while the
        /// bolster is live: the lowest level whose projection reaches it. Shown in the trainer window so
        /// its preview matches what training gives in Thidranki or the Old Frontiers.
        /// </summary>
        public static int GetTrainerRequirement(GamePlayer player, int requirement)
        {
            int live = GetLiveGrantLevel(player);
            if (live <= 0 || requirement <= 1)
                return requirement;

            return Math.Max(1, Math.Min(requirement, GetRequirementForProjection(requirement, player.Level, live)));
        }

        /// <summary>The lowest spec level that projects to at least <paramref name="requirement"/>.</summary>
        public static int GetRequirementForProjection(int requirement, int playerLevel, int bolsterLevel)
        {
            if (playerLevel <= 0 || bolsterLevel <= playerLevel)
                return requirement;

            int level = (int)Math.Ceiling(requirement * (double)playerLevel / bolsterLevel);
            while (level > 1 && ProjectSpecLevel(level - 1, playerLevel, bolsterLevel) >= requirement)
                level--;
            while (ProjectSpecLevel(level, playerLevel, bolsterLevel) < requirement)
                level++;
            return level;
        }

        /// <summary>Whether the style needs more spec than the player has trained.</summary>
        public static bool IsGranted(GamePlayer player, Style style)
        {
            if (player == null || style == null || string.IsNullOrEmpty(style.Spec))
                return false;

            return style.SpecLevelRequirement > player.GetBaseSpecLevel(style.Spec);
        }

        /// <summary>A granted style only works while the bolster that grants it is live.</summary>
        public static bool CanUse(GamePlayer player, Style style)
        {
            if (!IsGranted(player, style))
                return true;

            if (GetLiveGrantLevel(player) <= 0)
                return false;

            Specialization spec = player.GetSpecializationByName(style.Spec);
            return spec != null && style.SpecLevelRequirement <= GetStyleSpecLevel(player, spec, spec.Level);
        }

        /// <summary>
        /// Rebuilds the style component from the specs so bots and style lookups see the same styles
        /// as the skill list. Call before sending the skill list after the grant level changes.
        /// </summary>
        public static void Refresh(GamePlayer player)
        {
            if (player?.styleComponent == null)
                return;

            List<Style> styles = new();
            foreach (Specialization spec in player.GetSpecList())
                styles.AddRange(spec.GetStylesForLiving(player));

            HashSet<int> ids = new(styles.Count);
            foreach (Style style in styles)
                ids.Add(style.ID);

            StyleComponent component = player.styleComponent;
            if (component.NextCombatStyle != null && !ids.Contains(component.NextCombatStyle.ID))
                component.NextCombatStyle = null;
            if (component.NextCombatBackupStyle != null && !ids.Contains(component.NextCombatBackupStyle.ID))
                component.NextCombatBackupStyle = null;

            component.RemoveAllStyles();
            foreach (Style style in styles)
                component.AddStyle(style, false);
        }

        /// <summary>Delve lines naming the styles the bolster grants, or none.</summary>
        public static List<string> GetGrantedStyleLines(GamePlayer player)
        {
            List<string> lines = new();
            if (GetLiveGrantLevel(player) <= 0)
                return lines;

            foreach (Specialization spec in player.GetSpecList())
            {
                if (!spec.Trainable)
                    continue;

                List<string> names = new();
                foreach (Style style in spec.GetStylesForLiving(player))
                {
                    if (IsGranted(player, style))
                        names.Add(style.Name);
                }

                if (names.Count > 0)
                    lines.Add($"{spec.Name}: {string.Join(", ", names)}");
            }

            return lines;
        }

        /// <summary>Delve lines naming the spells the bolster grants, per spell line, or none.</summary>
        public static List<string> GetGrantedSpellLines(GamePlayer player)
        {
            List<string> lines = new();
            if (GetLiveGrantLevel(player) <= 0)
                return lines;

            foreach (Specialization spec in player.GetSpecList())
            {
                foreach (KeyValuePair<SpellLine, List<Skill>> pair in spec.GetLinesSpellsForLiving(player))
                {
                    List<string> names = new();
                    foreach (Skill skill in pair.Value)
                    {
                        if (skill is Spell spell && IsGranted(player, spell, pair.Key))
                            names.Add(spell.Name);
                    }

                    if (names.Count > 0)
                        lines.Add($"{pair.Key.Name}: {string.Join(", ", names)}");
                }
            }

            return lines;
        }
    }
}
