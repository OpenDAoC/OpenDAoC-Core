using System;
using System.Collections.Generic;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Startup-built lookup of spell ids to the friendly proc/charge names used by item searches.
    /// </summary>
    public static class ItemSpellTypeCache
    {
        private static readonly Logger log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private static Dictionary<int, string> _friendlyNameBySpellId = new();
        private static Dictionary<string, HashSet<int>> _spellIdsByFriendlyName = new(StringComparer.OrdinalIgnoreCase);

        public static bool IsInitialized => _friendlyNameBySpellId.Count > 0;

        public static void Initialize()
        {
            List<Spell> spells = SkillBase.GetAllSpells();
            Dictionary<int, string> friendlyNameBySpellId = new(capacity: spells.Count);
            Dictionary<string, HashSet<int>> spellIdsByFriendlyName = new(StringComparer.OrdinalIgnoreCase);

            foreach (Spell spell in spells)
            {
                if (spell == null || spell.ID <= 0)
                    continue;

                string friendlyName = GetFriendlyName(spell.SpellType);
                friendlyNameBySpellId[spell.ID] = friendlyName;

                if (!spellIdsByFriendlyName.TryGetValue(friendlyName, out HashSet<int> spellIds))
                {
                    spellIds = new HashSet<int>();
                    spellIdsByFriendlyName[friendlyName] = spellIds;
                }

                spellIds.Add(spell.ID);
            }

            _friendlyNameBySpellId = friendlyNameBySpellId;
            _spellIdsByFriendlyName = spellIdsByFriendlyName;

            if (log.IsInfoEnabled)
                log.Info($"{nameof(ItemSpellTypeCache)} initialized with {friendlyNameBySpellId.Count} spells across {spellIdsByFriendlyName.Count} types");
        }

        /// <summary>
        /// Friendly name for a single spell id, or null when the spell is unknown.
        /// </summary>
        public static string GetFriendlyNameBySpellId(int spellId)
        {
            if (spellId <= 0)
                return null;

            _friendlyNameBySpellId.TryGetValue(spellId, out string friendlyName);
            return friendlyName;
        }

        /// <summary>
        /// Every spell id matching a friendly name. Case insensitive, so callers can pass user supplied filter text.
        /// </summary>
        public static bool TryGetSpellIds(string friendlyName, out IReadOnlySet<int> spellIds)
        {
            if (string.IsNullOrEmpty(friendlyName))
            {
                spellIds = null;
                return false;
            }

            if (_spellIdsByFriendlyName.TryGetValue(friendlyName, out HashSet<int> matches))
            {
                spellIds = matches;
                return true;
            }

            spellIds = null;
            return false;
        }

        public static string GetFriendlyName(eSpellType spellType)
        {
            return spellType switch
            {
                eSpellType.AblativeArmor => "Ablative",
                eSpellType.DamageAdd => "Damage Add",
                eSpellType.DamageOverTime => "DoT",
                eSpellType.DamageOverTimeNoVariance => "DoT",
                eSpellType.DirectDamage => "DD",
                eSpellType.PowerHeal => "Power Heal",
                eSpellType.Bladeturn => "Bladeturn",
                eSpellType.CombatSpeedBuff => "Combat Speed Buff",
                eSpellType.DamageShield => "Damage Shield",
                eSpellType.Heal => "Heal",
                eSpellType.Lifedrain => "Lifedrain",
                eSpellType.LifedrainNoVariance => "Lifedrain",
                eSpellType.DexterityQuicknessDebuff => "DexterityQuicknessDebuff",
                eSpellType.StrengthConstitutionDebuff => "StrengthConstitutionDebuff",
                eSpellType.OffensiveProc => "OffensiveProc",
                eSpellType.OffensiveProcPvE => "OffensiveProc",
                eSpellType.HealthRegenBuff => "HealthRegenBuff",
                eSpellType.DefensiveProc => "DefensiveProc",
                _ => spellType.ToString()
            };
        }
    }
}
