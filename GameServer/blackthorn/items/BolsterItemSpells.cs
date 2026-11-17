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
    /// bolster level. In Thidranki, increases stop at the strongest equivalent item effect usable at level 35.
    /// </summary>
    public static class BolsterItemSpells
    {
        // Damage is not always damage: ablatives use it for absorption percent, and some utility
        // spells use it for counts. Only scale damage amounts; negative percentage damage stays unchanged.
        private static readonly HashSet<eSpellType> ScaledDamageTypes = new()
        {
            eSpellType.DirectDamage, eSpellType.DirectDamageNoVariance,
            eSpellType.DirectDamageWithDebuff, eSpellType.DirectDamageWithDebuffNoVariance,
            eSpellType.DamageOverTime, eSpellType.DamageOverTimeNoVariance,
            eSpellType.Lifedrain, eSpellType.LifedrainNoVariance, eSpellType.OmniLifedrain,
            eSpellType.DamageSpeedDecrease, eSpellType.DamageSpeedDecreaseNoVariance,
            eSpellType.DamageAdd, eSpellType.ResistBasedDamageAdd, eSpellType.DamageShield,
            eSpellType.PBAEDamage, eSpellType.Bolt,
        };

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
        private readonly record struct ScaledSpellKey(int SpellId, eSpellType SpellType, double Damage, double Value, double ScaledDamage, double ScaledValue);

        private static volatile BolsterItemSpellCaps ThidrankiCaps = new();

        /// <summary>Cold startup/reload only. Never query or scan item templates when a proc fires.</summary>
        public static void InitializeThidrankiCaps(IReadOnlyList<DbItemTemplate> items, IReadOnlyList<Spell> spells)
        {
            ThidrankiCaps = new BolsterItemSpellCaps(items, spells);
        }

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
        public static Spell GetScaledSpell(GamePlayer player, DbInventoryItem item, Spell spell, bool isCharge = false)
        {
            if (spell == null)
                return null;

            int multiplierPercent = (int)Math.Round(GetMultiplier(player, item) * 100);
            if (multiplierPercent <= 100)
                return spell;

            double multiplier = multiplierPercent / 100.0;
            BolsterItemSpellCaps.Amounts caps = player.BolsterType == EBolsterType.Thidranki
                ? ThidrankiCaps.GetAmounts(spell.SpellType, isCharge)
                : new(double.PositiveInfinity, double.PositiveInfinity);
            double damage = ScaledDamageTypes.Contains(spell.SpellType)
                ? ScaleAmount(spell.Damage, multiplier, caps.Damage) : spell.Damage;
            double value = ScaledValueTypes.Contains(spell.SpellType)
                ? ScaleAmount(spell.Value, multiplier, caps.Value) : spell.Value;
            if (damage == spell.Damage && value == spell.Value)
                return spell;

            // Final amounts are part of the key so capped/uncapped modes, charges, and reloaded
            // cap snapshots cannot accidentally share a differently scaled copy.
            ScaledSpellKey key = new(spell.ID, spell.SpellType, spell.Damage, spell.Value, damage, value);
            if (ScaledSpells.TryGetValue(key, out Spell scaled))
                return scaled;

            return ScaledSpells.GetOrAdd(key, CreateScaledSpell(spell, damage, value));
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

            string capLine = player.BolsterType == EBolsterType.Thidranki ? " (capped at level 35 item effects)" : "";
            return $"- Bolstered: procs and charges up to x{multiplier:0.00} while you are level {player.BolsterLevel}{capLine}.";
        }

        private static double ScaleAmount(double amount, double multiplier, double cap)
        {
            // Negative heal values are percentages. With no verified equivalent, leave the amount
            // alone rather than inventing a cap or applying an unbounded increase.
            if (amount <= 0 || cap <= 0)
                return amount;

            return Math.Min(cap, Math.Round(amount * multiplier, MidpointRounding.AwayFromZero));
        }

        private static Spell CreateScaledSpell(Spell source, double damage, double value)
        {
            Spell scaled = source.Copy();
            scaled.Damage = damage;
            scaled.Value = value;

            ScaledSpellMarks.AddOrUpdate(scaled, ScaledMark);
            return scaled;
        }
    }
}
