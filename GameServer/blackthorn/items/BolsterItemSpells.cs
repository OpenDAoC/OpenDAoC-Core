using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// [BT] Scales item procs and charges for players bolstered up (Thidranki, Old Frontiers, static encounters).
    /// Follows the bolster stat fill: the item is judged against the player's real level, then projected to the
    /// bolster level. An item at or above the real level acts like a bolster-level item; one below it only gains
    /// in proportion, so a low-level twink item never outgrows on-level gear.
    /// </summary>
    public static class BolsterItemSpells
    {
        // Spell types whose Value is an amount that grows with level (heal size, stat or AF points, resist percent,
        // absorb pool). Everything else keeps its Value: speed and haste percents, CC, utility.
        private static readonly HashSet<eSpellType> ScaledValueTypes = new()
        {
            eSpellType.Heal,
            eSpellType.CombatHeal,
            eSpellType.SpreadHeal,
            eSpellType.HealOverTime,
            eSpellType.OmniHeal,
            eSpellType.PBAoEHeal,
            eSpellType.PBAEHeal,
            eSpellType.MercHeal,
            eSpellType.EnduranceHeal,
            eSpellType.PowerHeal,
            eSpellType.HealthRegenBuff,

            eSpellType.StrengthBuff,
            eSpellType.DexterityBuff,
            eSpellType.ConstitutionBuff,
            eSpellType.AcuityBuff,
            eSpellType.StrengthConstitutionBuff,
            eSpellType.DexterityQuicknessBuff,
            eSpellType.BaseArmorFactorBuff,
            eSpellType.SpecArmorFactorBuff,
            eSpellType.PaladinArmorFactorBuff,

            eSpellType.StrengthDebuff,
            eSpellType.DexterityDebuff,
            eSpellType.ConstitutionDebuff,
            eSpellType.QuicknessDebuff,
            eSpellType.AcuityDebuff,
            eSpellType.StrengthConstitutionDebuff,
            eSpellType.DexterityQuicknessDebuff,
            eSpellType.DexterityConstitutionDebuff,
            eSpellType.ArmorFactorDebuff,

            eSpellType.BodyResistBuff,
            eSpellType.SpiritResistBuff,
            eSpellType.EnergyResistBuff,
            eSpellType.HeatResistBuff,
            eSpellType.ColdResistBuff,
            eSpellType.MatterResistBuff,
            eSpellType.HeatColdMatterBuff,
            eSpellType.BodySpiritEnergyBuff,
            eSpellType.BodyResistDebuff,
            eSpellType.SpiritResistDebuff,
            eSpellType.EnergyResistDebuff,
            eSpellType.HeatResistDebuff,
            eSpellType.ColdResistDebuff,
            eSpellType.MatterResistDebuff,

            eSpellType.AblativeArmor,
            eSpellType.MagicAblativeArmor,
            eSpellType.BothAblativeArmor,
        };

        // Keyed by value, not reference: Darkness Falls drops hand in a fresh level-scaled copy on every proc.
        private readonly record struct ScaledSpellKey(int SpellId, eSpellType SpellType, double Damage, double Value, int MultiplierPercent);

        private static readonly object ScaledMark = new();

        // Procs fire often; reuse the scaled copy for each source spell and multiplier.
        private static readonly ConcurrentDictionary<ScaledSpellKey, Spell> ScaledSpells = new();
        private static readonly ConditionalWeakTable<Spell, object> ScaledSpellMarks = new();

        /// <summary>
        /// How much the player's item procs and charges are scaled; 1 when they are not.
        /// </summary>
        public static double GetMultiplier(GamePlayer player, DbInventoryItem item)
        {
            // Potions are consumables bought for their level, not gear.
            if (!ServerProperties.Properties.BOLSTER_SCALE_ITEM_SPELLS)
                return 1.0;

            if (player == null || item == null || !player.Bolstered || GameInventoryItem.IsPotion(item))
                return 1.0;

            int bolsterLevel = player.BolsterLevel;
            int baseLevel = Math.Max((int)item.Level, (int)player.Level);
            if (baseLevel <= 0 || bolsterLevel <= baseLevel)
                return 1.0;

            return bolsterLevel / (double)baseLevel;
        }

        /// <summary>
        /// The proc or charge as the bolstered player casts it. Returns the spell unchanged when no scaling applies.
        /// </summary>
        public static Spell GetScaledSpell(GamePlayer player, DbInventoryItem item, Spell spell)
        {
            if (spell == null)
                return null;

            int multiplierPercent = (int)Math.Round(GetMultiplier(player, item) * 100);
            if (multiplierPercent <= 100)
                return spell;

            ScaledSpellKey key = new(spell.ID, spell.SpellType, spell.Damage, spell.Value, multiplierPercent);
            if (ScaledSpells.TryGetValue(key, out Spell scaled))
                return scaled;

            return ScaledSpells.GetOrAdd(key, CreateScaledSpell(spell, multiplierPercent / 100.0));
        }

        /// <summary>
        /// The spell level an item proc or charge uses for its hit chance while bolstered.
        /// </summary>
        public static int GetSpellLevel(GamePlayer player, DbInventoryItem item, int spellLevel)
        {
            double multiplier = GetMultiplier(player, item);
            if (multiplier <= 1.0)
                return spellLevel;

            return Math.Min(player.BolsterLevel, (int)Math.Round(spellLevel * multiplier));
        }

        /// <summary>
        /// True for a scaled copy made here. Such buffs must not outlive the bolster.
        /// </summary>
        public static bool IsScaled(Spell spell)
        {
            return spell != null && ScaledSpellMarks.TryGetValue(spell, out _);
        }

        /// <summary>
        /// Delve line telling the player the item's procs and charges are bolstered, or null.
        /// </summary>
        public static string GetDelveLine(GamePlayer player, DbInventoryItem item)
        {
            double multiplier = GetMultiplier(player, item);
            if (multiplier <= 1.0)
                return null;

            return $"- Bolstered: procs and charges x{multiplier:0.00} while you are level {player.BolsterLevel}.";
        }

        private static Spell CreateScaledSpell(Spell source, double multiplier)
        {
            Spell scaled = source.Copy();
            scaled.Damage = Math.Round(source.Damage * multiplier, MidpointRounding.AwayFromZero);

            if (ScaledValueTypes.Contains(source.SpellType))
                scaled.Value = Math.Round(source.Value * multiplier, MidpointRounding.AwayFromZero);

            ScaledSpellMarks.AddOrUpdate(scaled, ScaledMark);
            return scaled;
        }
    }
}
