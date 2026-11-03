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
        private static Dictionary<int, eSpellType> _spellTypeBySpellId = new();
        private static Dictionary<string, HashSet<int>> _spellIdsByFriendlyName = new(StringComparer.OrdinalIgnoreCase);

        private static readonly IReadOnlyDictionary<int, string> LegacyItemAbilityNames = new Dictionary<int, string>
        {
            [0] = "Any",
            [2] = "Arcane Leadership",
            [3] = "Buff Shear",
            [4] = "Rampage",
            [5] = "Armor Factor Buff",
            [6] = "Arrogance (Invocation)",
            [7] = "Arrogance",
            [9] = "Arch Magery",
            [10] = "Bedazzled",
            [11] = "Comprehension Boost",
            [12] = "Bladeturn",
            [13] = "Boon Of Kings",
            [14] = "Wave Of Healing",
            [15] = "Chained Direct Damage",
            [17] = "Add Spell Radius",
            [18] = "Aura Of Kings",
            [19] = "Block/Parry Boost",
            [20] = "Bolt",
            [21] = "Haste",
            [22] = "Heal All Over Time",
            [23] = "Illusion",
            [24] = "Mesmerize Duration Reduction",
            [25] = "Offensive Proc",
            [26] = "Pet Cast",
            [27] = "Resistance Decrease",
            [28] = "Spell Pulse",
            [29] = "Stun",
            [30] = "Cooldown Reset",
            [31] = "Create Item",
            [32] = "Physical Health Buffer",
            [33] = "Increase Melee Critical Damage Chance",
            [35] = "Increase Spell Critical Damage Chance",
            [36] = "Level Effectiveness",
            [37] = "Mesmerization Feedback",
            [38] = "Damage Reduction",
            [39] = "Direct Damage",
            [40] = "Disarmed",
            [41] = "Cheat Death",
            [42] = "Disease",
            [43] = "Disoriented",
            [44] = "Damage Conversion",
            [45] = "Damage Shield",
            [46] = "Siege Lore",
            [47] = "Damage To Power",
            [48] = "Decrease Casting Speed",
            [49] = "Effectiveness Debuff",
            [50] = "Tempest",
            [51] = "Summon Turret",
            [52] = "Summon",
            [53] = "Efficient Healing",
            [54] = "Enchanter Pet Boost",
            [55] = "Endurance Drain",
            [56] = "Endurance Heal",
            [58] = "Evade Boost",
            [59] = "Ignore Bladeturn",
            [60] = "Power Transfer",
            [61] = "Endurance Regen",
            [64] = "Defensive Proc",
            [65] = "Increase Fumble Chance",
            [66] = "Health Regen",
            [67] = "Heal Hits Over Time",
            [68] = "Weaponskill Buff",
            [70] = "Melee Absorption Debuff",
            [71] = "Power Regen",
            [72] = "Improved Stat Decrease",
            [73] = "Stun Feedback",
            [74] = "Cure Mesmerize",
            [75] = "Lifedrain",
            [76] = "Lore Debuff",
            [77] = "Mesmerize",
            [78] = "Melee Absorption",
            [79] = "Magic Health Buffer",
            [80] = "Attack Speed Decrease",
            [81] = "Efficient Endurance",
            [82] = "Dmg W/Resist Decrease",
            [84] = "Stealth",
            [85] = "Shield/Damage Return",
            [86] = "Dmg-Over-Time",
            [87] = "Resistance Enhancement",
            [88] = "Armor Wither",
            [89] = "Stat Drain",
            [90] = "Realm Lore",
            [91] = "Water Breathing",
            [92] = "Stat Enhancement",
            [93] = "Summon Elemental",
            [94] = "Improved Stat Enhancement",
            [95] = "Weight of a Feather",
            [96] = "Omni-Heal",
            [97] = "Parry",
            [98] = "Omni-Lifedrain",
            [99] = "Style Damage Shield",
            [100] = "Pet Scare",
            [101] = "Reset Quickcast",
            [102] = "Powershield",
            [103] = "Raise Dead",
            [104] = "Recovery",
            [105] = "Remove Negative Effect",
            [106] = "Heal",
            [107] = "Heal Bonus",
            [108] = "Replenish Power",
            [109] = "Damage Add",
            [110] = "Cost Reduction",
            [111] = "Resistance Bonus",
            [112] = "Reward Bonus",
            [113] = "Armor Factor Debuff",
            [114] = "Speed Decrease /w Damage",
            [115] = "Weaponskill Debuff",
            [116] = "Speed Enhancement",
            [117] = "Speed Decrease",
            [118] = "Spreadheal",
            [119] = "Stat Decrease",
            [120] = "Stealth Lore",
            [121] = "Vision Of Malice",
            [122] = "Increase Attack Speed",
            [123] = "Shatter Illusion",
        };

        public static bool IsInitialized => _friendlyNameBySpellId.Count > 0;

        public static void Initialize()
        {
            List<Spell> spells = SkillBase.GetAllSpells();
            Dictionary<int, string> friendlyNameBySpellId = new(capacity: spells.Count);
            Dictionary<int, eSpellType> spellTypeBySpellId = new(capacity: spells.Count);
            Dictionary<string, HashSet<int>> spellIdsByFriendlyName = new(StringComparer.OrdinalIgnoreCase);

            foreach (Spell spell in spells)
            {
                if (spell == null || spell.ID <= 0)
                    continue;

                string friendlyName = GetFriendlyName(spell.SpellType);
                friendlyNameBySpellId[spell.ID] = friendlyName;
                spellTypeBySpellId[spell.ID] = spell.SpellType;

                if (!spellIdsByFriendlyName.TryGetValue(friendlyName, out HashSet<int> spellIds))
                {
                    spellIds = new HashSet<int>();
                    spellIdsByFriendlyName[friendlyName] = spellIds;
                }

                spellIds.Add(spell.ID);
            }

            _friendlyNameBySpellId = friendlyNameBySpellId;
            _spellTypeBySpellId = spellTypeBySpellId;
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

        public static bool TryGetSpellType(int spellId, out eSpellType spellType)
        {
            if (spellId > 0 && _spellTypeBySpellId.TryGetValue(spellId, out spellType))
                return true;

            Spell spell = spellId > 0 ? SkillBase.GetSpellByID(spellId) : null;
            if (spell == null)
            {
                spellType = eSpellType.Unknown;
                return false;
            }

            spellType = spell.SpellType;
            return true;
        }

        public static string GetLegacyItemAbilityDescription(int itemAbilityId)
        {
            return LegacyItemAbilityNames.TryGetValue(itemAbilityId, out string name)
                ? $"{itemAbilityId} - {name}"
                : string.Empty;
        }

        public static bool MatchesLegacyItemAbility(int itemAbilityId, eSpellType spellType)
        {
            return itemAbilityId switch
            {
                2 => spellType == eSpellType.ArcaneLeadership,
                3 => spellType == eSpellType.RandomBuffShear,
                4 => spellType == eSpellType.Rampage,
                5 => spellType is eSpellType.AfHitsBuff or eSpellType.ArmorFactorBuff or eSpellType.BaseArmorFactorBuff or eSpellType.SpecArmorFactorBuff or eSpellType.PaladinArmorFactorBuff,
                6 or 7 => spellType == eSpellType.Arrogance,
                10 => spellType is eSpellType.Bedazzlement or eSpellType.ZoAura,
                12 => spellType == eSpellType.Bladeturn,
                19 => spellType == eSpellType.ParryBuff,
                20 => spellType == eSpellType.Bolt,
                21 => spellType is eSpellType.CelerityBuff or eSpellType.CombatSpeedBuff or eSpellType.HasteBuff,
                22 => spellType == eSpellType.AllRegenBuff,
                23 => spellType == eSpellType.IllusionSpell,
                25 => spellType is eSpellType.OffensiveProc or eSpellType.OffensiveProcPvE or eSpellType.TraitorsDaggerProc or eSpellType.ValkyrieOffensiveProc,
                27 => spellType is eSpellType.CrushResistDebuff or eSpellType.SlashResistDebuff or eSpellType.ThrustResistDebuff or eSpellType.StrengthConstitutionDebuff or eSpellType.DexterityQuicknessDebuff,
                29 => spellType == eSpellType.Stun,
                37 => spellType == eSpellType.CeremonialBracerMezz,
                32 => spellType is eSpellType.AblativeArmor or eSpellType.BothAblativeArmor,
                38 => spellType is eSpellType.Conversion or eSpellType.MagicConversion or eSpellType.DmgReductionAndPowerReturn,
                39 => spellType is eSpellType.DirectDamage or eSpellType.DirectDamageNoVariance,
                40 => spellType == eSpellType.Disarm,
                42 => spellType == eSpellType.Disease,
                44 => spellType is eSpellType.Conversion or eSpellType.MagicConversion,
                45 => spellType == eSpellType.DamageShield,
                47 => spellType == eSpellType.DamageToPower,
                48 => spellType == eSpellType.CastingSpeedDebuff,
                49 => spellType == eSpellType.EffectivenessDebuff,
                51 => spellType is eSpellType.SummonAnimistFnF or eSpellType.SummonAnimistFnFCustom,
                52 => spellType is eSpellType.Pet or eSpellType.SummonAnimistPet or eSpellType.SummonNoveltyPet or eSpellType.ZoSummon,
                55 => spellType == eSpellType.EnduranceDrain,
                56 => spellType == eSpellType.EnduranceHeal,
                58 => spellType == eSpellType.EvadeBuff,
                60 => spellType is eSpellType.PowerTransfer or eSpellType.ZahurPowerTransfer,
                61 => spellType == eSpellType.EnduranceRegenBuff,
                64 => spellType == eSpellType.DefensiveProc,
                65 => spellType == eSpellType.FumbleChanceDebuff,
                66 => spellType is eSpellType.HealthRegenBuff or eSpellType.BeadRegen,
                67 => spellType == eSpellType.HealOverTime,
                68 => spellType == eSpellType.WeaponSkillBuff,
                70 => spellType is eSpellType.ArmorAbsorptionDebuff,
                71 => spellType == eSpellType.PowerRegenBuff,
                74 => spellType == eSpellType.CureMezz,
                75 => spellType is eSpellType.Lifedrain or eSpellType.LifedrainNoVariance,
                77 => spellType == eSpellType.Mesmerize,
                78 => spellType is eSpellType.AblativeArmor,
                79 => spellType == eSpellType.MagicAblativeArmor,
                80 => spellType is eSpellType.CombatSpeedDebuff or eSpellType.DamageSpeedDecrease or eSpellType.StyleCombatSpeedDebuff,
                82 => spellType is eSpellType.DirectDamageWithDebuff or eSpellType.DirectDamageWithDebuffNoVariance,
                84 => spellType == eSpellType.StealthSkillBuff,
                86 => spellType is eSpellType.DamageOverTime or eSpellType.DamageOverTimeNoVariance,
                87 => spellType is eSpellType.AllMagicResistBuff or eSpellType.AllMagicResistsBuff or eSpellType.AllMeleeResistsBuff or eSpellType.AllResistsBuff or eSpellType.CrushResistBuff or eSpellType.SlashResistBuff or eSpellType.ThrustResistBuff,
                89 => spellType is eSpellType.PowerTransfer or eSpellType.StrengthConstitutionDebuff or eSpellType.DexterityQuicknessDebuff,
                90 => spellType == eSpellType.RealmLore,
                91 => spellType == eSpellType.WaterBreathing,
                92 => spellType is eSpellType.AcuityBuff or eSpellType.AllStatsBarrel or eSpellType.AllStatsBarrelWeak or eSpellType.ConstitutionBuff or eSpellType.DexterityBuff or eSpellType.DexterityQuicknessBuff or eSpellType.StrengthBuff or eSpellType.StrengthConstitutionBuff,
                93 => spellType == eSpellType.SummonElemental,
                99 => spellType == eSpellType.StyleDmgAbs,
                96 => spellType is eSpellType.OmniHeal or eSpellType.ZahurHealProc,
                97 => spellType == eSpellType.ParryBuff,
                98 => spellType == eSpellType.OmniLifedrain,
                102 => spellType == eSpellType.Powershield,
                103 => spellType == eSpellType.Resurrect,
                104 => spellType == eSpellType.YouthIllness,
                105 => spellType is eSpellType.CureAll or eSpellType.CureDisease or eSpellType.CurePoison,
                106 => spellType == eSpellType.Heal,
                108 => spellType == eSpellType.PowerHeal,
                109 => spellType == eSpellType.DamageAdd,
                111 => spellType is eSpellType.BodyResistBuff or eSpellType.SpiritResistBuff or eSpellType.EnergyResistBuff or eSpellType.HeatResistBuff or eSpellType.ColdResistBuff or eSpellType.MatterResistBuff or eSpellType.CrushSlashThrustBuff,
                113 => spellType == eSpellType.ArmorFactorDebuff,
                114 => spellType == eSpellType.DamageSpeedDecrease,
                115 => spellType == eSpellType.WeaponSkillConstitutionDebuff,
                116 => spellType is eSpellType.SpeedEnhancement or eSpellType.SpeedGem or eSpellType.SpeedOfTheRealm,
                117 => spellType == eSpellType.SpeedDecrease,
                118 => spellType == eSpellType.SpreadHeal,
                119 => spellType is eSpellType.StrengthDebuff or eSpellType.DexterityDebuff or eSpellType.ConstitutionDebuff or eSpellType.StrengthConstitutionDebuff or eSpellType.DexterityQuicknessDebuff or eSpellType.AcuityDebuff,
                122 => spellType is eSpellType.CelerityBuff or eSpellType.CombatSpeedBuff,
                _ => false,
            };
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
