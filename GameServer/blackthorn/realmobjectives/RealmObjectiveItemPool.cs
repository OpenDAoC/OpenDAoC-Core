using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// The items an objective reward can carry, as a common and a rare pool for each realm. A realm's
    /// pool is the shared items plus its own, so nobody is given an item meant for another realm.
    ///
    /// Whether a reward carries an item at all is rolled first, on the reward's own item chance.
    /// This decides only which item: rare or common, then one of that pool, each equally likely.
    /// </summary>
    public sealed class RealmObjectiveItemPool
    {
        /// <summary>The chance an item is picked from the rare pool rather than the common one.</summary>
        public const double RareChance = 0.25;

        /// <summary>The rare chance for an account sworn to the realm. Nothing else changes it.</summary>
        public const double SwornRareChance = 0.35;

        private static readonly eRealm[] PlayerRealms = { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia };

        private readonly Dictionary<eRealm, string[]> _common = new();
        private readonly Dictionary<eRealm, string[]> _rare = new();

        public RealmObjectiveItemPool(
            string[] sharedCommon,
            string[] sharedRare,
            IReadOnlyDictionary<eRealm, string[]> realmCommon,
            IReadOnlyDictionary<eRealm, string[]> realmRare)
        {
            for (int index = 0; index < PlayerRealms.Length; index++)
            {
                eRealm realm = PlayerRealms[index];
                _common[realm] = Combine(sharedCommon, realmCommon, realm);
                _rare[realm] = Combine(sharedRare, realmRare, realm);
            }
        }

        private RealmObjectiveItemPool(Dictionary<eRealm, string[]> common, Dictionary<eRealm, string[]> rare)
        {
            _common = common;
            _rare = rare;
        }

        public static double GetRareChance(bool sworn)
        {
            return sworn ? SwornRareChance : RareChance;
        }

        /// <summary>Every item the realm could be given of one rarity.</summary>
        public IReadOnlyList<string> GetPool(eRealm realm, bool rare)
        {
            return (rare ? _rare : _common).TryGetValue(realm, out string[] pool) ? pool : Array.Empty<string>();
        }

        /// <summary>
        /// Picks the item for a reward that has already won its item roll. <paramref name="rarityRoll"/>
        /// and <paramref name="pickRoll"/> are each a roll from 0 inclusive to 1 exclusive. Falls back
        /// to the other rarity if the one rolled is empty, and returns null only if both are.
        /// </summary>
        public string Pick(eRealm realm, bool sworn, double rarityRoll, double pickRoll)
        {
            bool rare = rarityRoll < GetRareChance(sworn);
            IReadOnlyList<string> pool = GetPool(realm, rare);

            if (pool.Count == 0)
                pool = GetPool(realm, !rare);

            if (pool.Count == 0)
                return null;

            return pool[Math.Min(pool.Count - 1, (int) (pickRoll * pool.Count))];
        }

        /// <summary>
        /// A copy holding only the items <paramref name="exists"/> accepts, so a name the database
        /// does not have yet is never handed out. Each item left out is reported once through
        /// <paramref name="onMissing"/>.
        /// </summary>
        public RealmObjectiveItemPool Resolve(Func<string, bool> exists, Action<string> onMissing)
        {
            Dictionary<string, bool> checkedIds = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<eRealm, string[]> common = new();
            Dictionary<eRealm, string[]> rare = new();

            foreach (KeyValuePair<eRealm, string[]> entry in _common)
                common[entry.Key] = Filter(entry.Value, exists, onMissing, checkedIds);

            foreach (KeyValuePair<eRealm, string[]> entry in _rare)
                rare[entry.Key] = Filter(entry.Value, exists, onMissing, checkedIds);

            return new RealmObjectiveItemPool(common, rare);
        }

        private static string[] Combine(string[] shared, IReadOnlyDictionary<eRealm, string[]> byRealm, eRealm realm)
        {
            string[] own = byRealm.TryGetValue(realm, out string[] realmItems) ? realmItems : Array.Empty<string>();
            string[] combined = new string[shared.Length + own.Length];
            shared.CopyTo(combined, 0);
            own.CopyTo(combined, shared.Length);
            return combined;
        }

        private static string[] Filter(string[] ids, Func<string, bool> exists, Action<string> onMissing, Dictionary<string, bool> checkedIds)
        {
            List<string> kept = new(ids.Length);

            for (int index = 0; index < ids.Length; index++)
            {
                string id = ids[index];

                if (!checkedIds.TryGetValue(id, out bool found))
                {
                    found = exists(id);
                    checkedIds[id] = found;

                    if (!found)
                        onMissing?.Invoke(id);
                }

                if (found)
                    kept.Add(id);
            }

            return kept.ToArray();
        }
    }

    /// <summary>
    /// The PvE objective reward items: the amplification, acceleration and deceleration patterns.
    /// Skin patterns are not among them. Listed by the ids they are meant to have; one the database
    /// spells differently is left out of the pool until it is corrected there.
    /// </summary>
    public static class PveRewardPatterns
    {
        private static readonly string[] SharedCommon =
        {
            "common_ablative_amplification_pattern", "common_celeric_amplification_pattern", "common_crippling_amplification_pattern",
            "common_direct_damage_amplification_pattern", "common_endurance_amplification_pattern", "common_erosion_amplification_pattern",
            "common_healing_amplification_pattern", "common_lifedrain_amplification_pattern", "common_mana_amplification_pattern",
            "common_regeneration_amplification_pattern", "common_retribution_amplification_pattern", "common_shard_amplification_pattern",
            "common_shield_acceleration_pattern", "common_shield_deceleration_pattern", "common_staff_deceleration_pattern",
            "common_vulcanic_amplification_pattern", "common_withering_amplification_pattern"
        };

        private static readonly string[] SharedRare =
        {
            "rare_ablative_amplification_pattern", "rare_celeric_amplification_pattern", "rare_crippling_amplification_pattern",
            "rare_direct_damage_amplification_pattern", "rare_endurance_amplification_pattern", "rare_erosion_amplification_pattern",
            "rare_healing_amplification_pattern", "rare_lifedrain_amplification_pattern", "rare_mana_amplification_pattern",
            "rare_regeneration_amplification_pattern", "rare_retribution_amplification_pattern", "rare_shard_amplification_pattern",
            "rare_shield_acceleration_pattern", "rare_shield_deceleration_pattern", "rare_staff_deceleration_pattern",
            "rare_vulcanic_amplification_pattern", "rare_withering_amplification_pattern"
        };

        private static readonly string[] AlbionCommon =
        {
            "common_crossbow_acceleration_pattern", "common_crossbow_deceleration_pattern", "common_flexible_acceleration_pattern",
            "common_flexible_deceleration_pattern", "common_lefthand_crush_acceleration_pattern", "common_lefthand_crush_deceleration_pattern",
            "common_lefthand_slash_acceleration_pattern", "common_lefthand_slash_deceleration_pattern", "common_lefthand_thrust_acceleration_pattern",
            "common_lefthand_thrust_deceleration_pattern", "common_longbow_acceleration_pattern", "common_longbow_deceleration_pattern",
            "common_polearm_acceleration_pattern", "common_polearm_deceleration_pattern", "common_righthand_crush_acceleration_pattern",
            "common_righthand_crush_deceleration_pattern", "common_righthand_slash_acceleration_pattern", "common_righthand_slash_deceleration_pattern",
            "common_righthand_thrust_acceleration_pattern", "common_righthand_thrust_deceleration_pattern", "common_short_bow_acceleration_pattern",
            "common_short_bow_deceleration_pattern", "common_staff_acceleration_pattern", "common_two_handed_acceleration_pattern",
            "common_two_handed_deceleration_pattern"
        };

        private static readonly string[] AlbionRare =
        {
            "rare_crossbow_acceleration_pattern", "rare_crossbow_deceleration_pattern", "rare_flexible_acceleration_pattern",
            "rare_flexible_deceleration_pattern", "rare_lefthand_crush_acceleration_pattern", "rare_lefthand_crush_deceleration_pattern",
            "rare_lefthand_slash_acceleration_pattern", "rare_lefthand_slash_deceleration_pattern", "rare_lefthand_thrust_acceleration_pattern",
            "rare_lefthand_thrust_deceleration_pattern", "rare_longbow_acceleration_pattern", "rare_longbow_deceleration_pattern",
            "rare_polearm_acceleration_pattern", "rare_polearm_deceleration_pattern", "rare_righthand_crush_acceleration_pattern",
            "rare_righthand_crush_deceleration_pattern", "rare_righthand_slash_acceleration_pattern", "rare_righthand_slash_deceleration_pattern",
            "rare_righthand_thrust_acceleration_pattern", "rare_righthand_thrust_deceleration_pattern", "rare_short_bow_acceleration_pattern",
            "rare_short_bow_deceleration_pattern", "rare_staff_acceleration_pattern", "rare_two_handed_acceleration_pattern",
            "rare_two_handed_deceleration_pattern"
        };

        private static readonly string[] MidgardCommon =
        {
            "common_composite_bow_acceleration_pattern", "common_composite_bow_deceleration_pattern", "common_hand-to-hand_acceleration_pattern",
            "common_hand-to-hand_deceleration_pattern", "common_lefthand_axe_acceleration_pattern", "common_lefthand_axe_deceleration_pattern",
            "common_righthand_axe_acceleration_pattern", "common_righthand_axe_deceleration_pattern", "common_righthand_hammer_acceleration_pattern",
            "common_righthand_hammer_deceleration_pattern", "common_righthand_sword_acceleration_pattern", "common_righthand_sword_deceleration_pattern",
            "common_spear_acceleration_pattern", "common_spear_deceleration_pattern", "common_twohanded_axe_acceleration_pattern",
            "common_twohanded_axe_deceleration_pattern", "common_twohanded_hammer_acceleration_pattern", "common_twohanded_hammer_deceleration_pattern",
            "common_twohanded_sword_acceleration_pattern", "common_twohanded_sword_deceleration_pattern"
        };

        private static readonly string[] MidgardRare =
        {
            "rare_composite_bow_acceleration_pattern", "rare_composite_bow_deceleration_pattern", "rare_hand-to-hand_acceleration_pattern",
            "rare_hand-to-hand_deceleration_pattern", "rare_lefthand_axe_acceleration_pattern", "rare_lefthand_axe_deceleration_pattern",
            "rare_righthand_axe_acceleration_pattern", "rare_righthand_axe_deceleration_pattern", "rare_righthand_hammer_acceleration_pattern",
            "rare_righthand_hammer_deceleration_pattern", "rare_righthand_sword_acceleration_pattern", "rare_righthand_sword_deceleration_pattern",
            "rare_spear_acceleration_pattern", "rare_spear_deceleration_pattern", "rare_twohanded_axe_acceleration_pattern",
            "rare_twohanded_axe_deceleration_pattern", "rare_twohanded_hammer_acceleration_pattern", "rare_twohanded_hammer_deceleration_pattern",
            "rare_twohanded_sword_acceleration_pattern", "rare_twohanded_sword_deceleration_pattern"
        };

        private static readonly string[] HiberniaCommon =
        {
            "common_celtic_spear_acceleration_pattern", "common_celtic_spear_deceleration_pattern", "common_large_weapon_acceleration_pattern",
            "common_large_weapon_deceleration_pattern", "common_lefthand_blade_acceleration_pattern", "common_lefthand_blade_deceleration_pattern",
            "common_lefthand_blunt_acceleration_pattern", "common_lefthand_blunt_deceleration_pattern", "common_lefthand_piercing_acceleration_pattern",
            "common_lefthand_piercing_deceleration_pattern", "common_recurved_bow_acceleration_pattern", "common_recurved_bow_deceleration_pattern",
            "common_righthand_blade_acceleration_pattern", "common_righthand_blade_deceleration_pattern", "common_righthand_blunt_acceleration_pattern",
            "common_righthand_blunt_deceleration_pattern", "common_righthand_piercing_acceleration_pattern", "common_righthand_piercing_deceleration_pattern",
            "common_scythe_acceleration_pattern", "common_scythe_deceleration_pattern"
        };

        private static readonly string[] HiberniaRare =
        {
            "rare_celtic_spear_acceleration_pattern", "rare_celtic_spear_deceleration_pattern", "rare_large_weapon_acceleration_pattern",
            "rare_large_weapon_deceleration_pattern", "rare_lefthand_blade_acceleration_pattern", "rare_lefthand_blade_deceleration_pattern",
            "rare_lefthand_blunt_acceleration_pattern", "rare_lefthand_blunt_deceleration_pattern", "rare_lefthand_piercing_acceleration_pattern",
            "rare_lefthand_piercing_deceleration_pattern", "rare_recurved_bow_acceleration_pattern", "rare_recurved_bow_deceleration_pattern",
            "rare_righthand_blade_acceleration_pattern", "rare_righthand_blade_deceleration_pattern", "rare_righthand_blunt_acceleration_pattern",
            "rare_righthand_blunt_deceleration_pattern", "rare_righthand_piercing_acceleration_pattern", "rare_righthand_piercing_deceleration_pattern",
            "rare_scythe_acceleration_pattern", "rare_scythe_deceleration_pattern"
        };

        public static RealmObjectiveItemPool Pool { get; } = new(
            sharedCommon: SharedCommon,
            sharedRare: SharedRare,
            realmCommon: new Dictionary<eRealm, string[]>
            {
                [eRealm.Albion] = AlbionCommon,
                [eRealm.Midgard] = MidgardCommon,
                [eRealm.Hibernia] = HiberniaCommon
            },
            realmRare: new Dictionary<eRealm, string[]>
            {
                [eRealm.Albion] = AlbionRare,
                [eRealm.Midgard] = MidgardRare,
                [eRealm.Hibernia] = HiberniaRare
            });
    }
}
