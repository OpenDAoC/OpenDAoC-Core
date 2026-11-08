using System;
using System.Collections.Generic;
using System.Globalization;
using DOL.Database;
using DOL.GS.PropertyCalc;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>One part of a combat number: what it is and what it adds.</summary>
    public sealed class CharacterSheetFormulaLineDto
    {
        public string label { get; set; }
        public string value { get; set; }
    }

    /// <summary>How a combat number on the character sheet is worked out: the formula, then its parts.</summary>
    public sealed class CharacterSheetFormulaDto
    {
        public string formula { get; set; }
        public List<CharacterSheetFormulaLineDto> lines { get; set; } = new();
        public string note { get; set; }
    }

    /// <summary>
    /// The Character window's combat tooltips: each combat number taken apart the way its property calculator
    /// (GameServer/propertycalc) or GamePlayer works it out. Keyed like CharacterSheetCombatDto's fields.
    /// Keep these in step with the calculators they mirror.
    /// </summary>
    public static class CharacterSheetFormulas
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static string Signed(int v) => v > 0 ? $"+{v}" : v.ToString(Inv);
        private static string Signed(double v, int digits = 1) => (v > 0 ? "+" : "") + Math.Round(v, digits).ToString(Inv);
        private static string Pct(double v, int digits = 1) => Signed(v, digits) + "%";

        private sealed class Builder
        {
            public readonly CharacterSheetFormulaDto Dto;
            public Builder(string formula) => Dto = new CharacterSheetFormulaDto { formula = formula };
            public Builder Line(string label, string value)
            {
                Dto.lines.Add(new CharacterSheetFormulaLineDto { label = label, value = value });
                return this;
            }
            /// <summary>A line only when it adds something.</summary>
            public Builder Some(string label, int value, string suffix = "")
            {
                if (value != 0)
                    Line(label, Signed(value) + suffix);
                return this;
            }
            public Builder Note(string note)
            {
                Dto.note = note;
                return this;
            }
        }

        public static Dictionary<string, CharacterSheetFormulaDto> Build(GamePlayer player)
        {
            var result = new Dictionary<string, CharacterSheetFormulaDto>();
            void Add(string key, Func<GamePlayer, CharacterSheetFormulaDto> build)
            {
                try
                {
                    CharacterSheetFormulaDto dto = build(player);
                    if (dto != null)
                        result[key] = dto;
                }
                catch
                {
                    // A breakdown that cannot be worked out (odd class, no weapon) just has no tooltip.
                }
            }

            Add("maxHealth", MaxHealth);
            Add("maxMana", MaxMana);
            Add("maxEndurance", MaxEndurance);
            Add("armorFactor", ArmorFactor);
            Add("weaponSkill", WeaponSkill);
            Add("weaponDamage", WeaponDamage);
            Add("meleeSpeed", SwingSpeed);
            Add("meleeHaste", p => Haste(p, eProperty.MeleeSpeed, "Mastery of Arms"));
            Add("castSpeed", p => Haste(p, eProperty.CastingSpeed, "Mastery of the Art"));
            Add("meleeDamage", p => DamagePercent(p, eProperty.MeleeDamage));
            Add("spellDamage", p => DamagePercent(p, eProperty.SpellDamage));
            Add("styleDamage", StyleDamage);
            Add("critMelee", CritMelee);
            Add("critSpell", CritSpell);
            Add("critHeal", CritHeal);
            Add("evade", Evade);
            Add("parry", Parry);
            Add("block", Block);
            Add("spellRange", SpellRange);
            return result;
        }

        // MaxHealthCalculator
        private static CharacterSheetFormulaDto MaxHealth(GamePlayer p)
        {
            eProperty prop = eProperty.MaxHealth;
            int level = p.LevelToUse;
            int con = p.GetModified(eProperty.Constitution);
            int hpBase = p.CalculateMaxHealth(level, con);
            int buff = p.BaseBuffBonusCategory[prop];
            if (buff < 0)
                buff = (int) ((1 + buff / -100.0) * hpBase) - hpBase;
            int cap = MaxHealthCalculator.GetItemBonusCap(p) + MaxHealthCalculator.GetItemBonusCapIncrease(p);
            int items = Math.Min(p.ItemBonus[prop], cap);
            if (p.Bolstered)
                items = cap;
            int scars = p.HasAbility(Abilities.ScarsOfBattle) && level >= 40 ? Math.Min(level - 40, 10) : 0;
            int toughnessPct = p.AbilityBonus[eProperty.Of_Toughness];

            var b = new Builder("base × (1 + Toughness %) + items + buffs + Toughness")
                .Line($"Base (level {level}, Con {con})", hpBase.ToString(Inv));
            if (scars > 0)
                b.Line("Scars of Battle", $"+{scars}% of base");
            b.Some("Toughness (multiplier)", toughnessPct, "%")
                .Line($"Items (cap {cap})", Signed(items))
                .Some("Buffs", buff)
                .Some("Toughness", p.AbilityBonus[prop]);
            if (p.Bolstered)
                b.Note("Bolstered: items count as the full cap.");
            return b.Dto;
        }

        // MaxManaCalculator
        private static CharacterSheetFormulaDto MaxMana(GamePlayer p)
        {
            eStat manaStat = p.CharacterClass.ManaStat;
            if (manaStat is eStat.UNDEFINED)
            {
                if ((eCharacterClass) p.CharacterClass.ID is eCharacterClass.Vampiir)
                    manaStat = eStat.STR;
                else
                    return null;
            }

            int level = p.LevelToUse;
            eProperty prop = eProperty.MaxMana;
            int statValue = p.GetModified((eProperty) manaStat);
            int manaBase = p.CalculateMaxMana(level, statValue);
            int flatCap = level / 2 + 1;
            int poolCap = level / 2 + Math.Min(p.ItemBonus[eProperty.PowerPoolCapBonus], level);
            int flatItems = Math.Min(flatCap, p.ItemBonus[prop]);
            int poolItems = Math.Min(poolCap, p.ItemBonus[eProperty.PowerPool]);

            return new Builder("(base × (1 + Ethereal Bond %) + items + Ethereal Bond) × (1 + power pool %)")
                .Line($"Base (level {level}, {StatName(manaStat)} {statValue})", manaBase.ToString(Inv))
                .Some("Ethereal Bond (multiplier)", p.AbilityBonus[eProperty.PowerPool], "%")
                .Line($"Items, power (cap {flatCap})", Signed(flatItems))
                .Some("Ethereal Bond", p.AbilityBonus[prop])
                .Line($"Items, power pool (cap {poolCap}%)", Signed(poolItems) + "%")
                .Dto;
        }

        // FatigueCalculator
        private static CharacterSheetFormulaDto MaxEndurance(GamePlayer p)
        {
            int items = Math.Min(15, p.ItemBonus[eProperty.Fatigue]);
            return new Builder("base × (1 + items %)")
                .Line("Base", p.DBMaxEndurance.ToString(Inv))
                .Line("Items, fatigue (cap 15%)", Signed(items) + "%")
                .Dto;
        }

        // GamePlayer.EffectiveOverallAF and ArmorFactorCalculator
        private static CharacterSheetFormulaDto ArmorFactor(GamePlayer p)
        {
            eProperty prop = eProperty.ArmorFactor;
            int level = p.LevelToUse;
            int bonusAF = p.GetModified(prop);
            int armourAF = p.EffectiveOverallAF - bonusAF;
            int specCap = (int) (level * 1.875);

            return new Builder("worn armour (with base buff, capped) + spec buff + items + other")
                .Line("Worn armour and base AF buff", armourAF.ToString(Inv))
                .Line($"Spec AF buff (cap {specCap})", Signed(Math.Min(specCap, p.SpecBuffBonusCategory[prop])))
                .Line($"Items (cap {level})", Signed(Math.Min(level, p.ItemBonus[prop])))
                .Some("Chants and other", p.OtherBonus[prop])
                .Some("Blackthorn bonuses", p.BlackthornCategory[prop])
                .Some("Debuffs", -Math.Abs(p.DebuffCategory[prop]))
                .Note("Armour pieces count by hit chance (torso 40%, legs 25%, arms 15%, head, hands, feet 10%), each at its quality and condition, raised by its absorb.")
                .Dto;
        }

        // GamePlayer.GetDisplayedWeaponSkill and WeaponSkillPercentCalculator
        private static CharacterSheetFormulaDto WeaponSkill(GamePlayer p)
        {
            DbInventoryItem weapon = p.ActiveWeapon;
            if (weapon == null)
                return null;

            int trainedSpec = p.WeaponBaseSpecLevel(weapon);
            int itemBonus = 0;
            int realmBonus = 0;
            if (trainedSpec > 0)
            {
                string specName = SkillBase.ObjectTypeToSpec((eObjectType) weapon.Object_Type);
                if (specName != null)
                    itemBonus = p.GetModifiedFromItems(SkillBase.SpecToSkill(specName));
                realmBonus = p.RealmLevel / 10;
            }
            int weaponSpec = trainedSpec > 0 ? trainedSpec + itemBonus + realmBonus : 0;
            bool ranged = (eInventorySlot) weapon.SlotPosition is eInventorySlot.DistanceWeapon;
            int classBase = ranged ? p.CharacterClass.WeaponSkillRangedBase : p.CharacterClass.WeaponSkillBase;
            int stat = p.GetWeaponStat(weapon) & ~1;
            int percent = p.GetModified(eProperty.WeaponSkill);

            return new Builder("level × class base / 20 × (200 + items) / 500 × (100 + (stat − 50) / 2)% × (100 + spec)% × bonus %")
                .Line($"Level {p.LevelToUse} × class base {classBase} / 20", (p.LevelToUse * classBase / 20).ToString(Inv))
                .Line("Items, weapon skill", Signed(itemBonus))
                .Line("Weapon stat (rounded down to even)", stat.ToString(Inv))
                .Line($"Spec (trained {trainedSpec}, items {Signed(itemBonus)}, realm {Signed(realmBonus)})", weaponSpec.ToString(Inv))
                .Line("Weapon skill bonus", $"{percent}%")
                .Note("Each step rounds down.")
                .Dto;
        }

        // GamePlayer.WeaponDamage
        private static CharacterSheetFormulaDto WeaponDamage(GamePlayer p)
        {
            DbInventoryItem weapon = p.ActiveWeapon;
            if (weapon == null)
                return null;

            double dpsCap = p.GetWeaponDpsCap();
            double dps = p.Bolstered ? (12 + 3 * p.LevelToUse) * 0.1 : weapon.DPS_AF * 0.1;
            var b = new Builder("min(weapon DPS, cap) × (1 + DPS bonus %) × quality × condition")
                .Line(p.Bolstered ? "Weapon DPS (bolstered)" : "Weapon DPS", dps.ToString("0.0", Inv))
                .Line($"DPS cap (level {p.LevelToUse}{(p.RealmLevel > 39 ? ", RR5+" : "")})", dpsCap.ToString("0.0", Inv))
                .Some("DPS bonus", p.GetModified(eProperty.DPS), "%")
                .Line("Quality", $"{weapon.Quality}%")
                .Line("Condition", $"{weapon.ConditionPercent}%");
            return b.Dto;
        }

        // AttackComponent.GetWeaponAttackSpeeds (the active weapon alone)
        private static CharacterSheetFormulaDto SwingSpeed(GamePlayer p)
        {
            DbInventoryItem weapon = p.ActiveWeapon;
            if (weapon == null || weapon.SPD_ABS == 0)
                return null;

            bool ranged = (eObjectType) weapon.Object_Type is eObjectType.Fired or eObjectType.Longbow or eObjectType.Crossbow or eObjectType.RecurveBow or eObjectType.CompositeBow;
            int quickness = Math.Min(250, p.Quickness);
            eProperty speedProp = !ranged ? eProperty.MeleeSpeed : Properties.ALLOW_OLD_ARCHERY ? eProperty.ArcherySpeed : eProperty.CastingSpeed;
            double haste = 100 - p.GetModified(speedProp) / 10.0;

            return new Builder("weapon speed × (1 − (Qui − 50) × 0.2%) × (1 − haste %), at least 1.5 s")
                .Line("Weapon speed", $"{weapon.SPD_ABS / 10.0:0.0}s")
                .Line($"Quickness {quickness} (cap 250)", Pct(-(quickness - 50) * 0.2))
                .Line(ranged ? "Archery haste" : "Melee haste", Pct(-haste))
                .Dto;
        }

        // AttackSpeedPercentCalculator
        private static CharacterSheetFormulaDto Haste(GamePlayer p, eProperty prop, string abilityName)
        {
            int buffs = p.BaseBuffBonusCategory[prop] + p.SpecBuffBonusCategory[prop];
            int debuffs = Math.Abs(p.DebuffCategory[prop]);
            return new Builder($"buffs, then {abilityName} and items each take their share of what is left")
                .Some("Buffs", buffs, "%")
                .Some("Debuffs", -debuffs, "%")
                .Line(abilityName, Signed(p.AbilityBonus[prop]) + "%")
                .Line("Items (cap 10%)", Signed(Math.Min(10, p.ItemBonus[prop])) + "%")
                .Note("b + (1 − b%) × realm ability, then + (1 − that %) × items.")
                .Dto;
        }

        // MeleeDamagePercentCalculator, SpellDamagePercentCalculator
        private static CharacterSheetFormulaDto DamagePercent(GamePlayer p, eProperty prop)
        {
            return new Builder("realm abilities + buffs + items − debuffs")
                .Line("Realm abilities", Signed(p.AbilityBonus[prop]) + "%")
                .Some("Buffs", p.BaseBuffBonusCategory[prop] + p.SpecBuffBonusCategory[prop], "%")
                .Line("Items (cap 10%)", Signed(Math.Min(10, p.ItemBonus[prop])) + "%")
                .Some("Debuffs", -Math.Abs(p.DebuffCategory[prop]), "%")
                .Dto;
        }

        // StyleDamagePercentCalculator
        private static CharacterSheetFormulaDto StyleDamage(GamePlayer p) =>
            new Builder("items, capped at 10%")
                .Line("Items (cap 10%)", Signed(Math.Min(10, p.ItemBonus[eProperty.StyleDamage])) + "%")
                .Dto;

        // CriticalMeleeHitChanceCalculator
        private static CharacterSheetFormulaDto CritMelee(GamePlayer p)
        {
            eProperty prop = eProperty.CriticalMeleeHitChance;
            if (EffectListService.GetEffectOnTarget(p, eEffect.Berserk) != null)
                return new Builder("Berserk: every hit is a critical").Line("Berserk", "100%").Dto;
            return new Builder("10% + realm abilities + other, capped at 50%")
                .Line("Base", "10%")
                .Line("Realm abilities", Signed(p.AbilityBonus[prop]) + "%")
                .Some("Other", p.OtherBonus[prop], "%")
                .Dto;
        }

        // CriticalSpellHitChanceCalculator
        private static CharacterSheetFormulaDto CritSpell(GamePlayer p)
        {
            bool listCaster = p.CharacterClass.ClassType is eClassType.ListCaster;
            return new Builder("list casters 10% + realm abilities, capped at 50%")
                .Line(listCaster ? "Base (list caster)" : "Base", listCaster ? "10%" : "0%")
                .Line("Realm abilities", Signed(p.AbilityBonus[eProperty.CriticalSpellHitChance]) + "%")
                .Dto;
        }

        // CriticalHealHitChanceCalculator
        private static CharacterSheetFormulaDto CritHeal(GamePlayer p) =>
            new Builder("realm abilities, capped at 50%")
                .Line("Realm abilities", Signed(p.AbilityBonus[eProperty.CriticalHealHitChance]) + "%")
                .Dto;

        // The buff, debuff and ability parts every defence adds (EvadeChanceCalculator, ParryChanceCalculator).
        private static Builder DefenceBonuses(Builder b, GamePlayer p, eProperty prop) =>
            b.Some("Buffs", p.BaseBuffBonusCategory[prop] + p.SpecBuffBonusCategory[prop], "%")
                .Some("Debuffs", -p.DebuffCategory[prop], "%")
                .Some("Other", p.OtherBonus[prop], "%")
                .Some("Realm abilities", p.AbilityBonus[prop], "%");

        // EvadeChanceCalculator
        private static CharacterSheetFormulaDto Evade(GamePlayer p)
        {
            int level = p.HasAbility(Abilities.Evade) ? p.GetAbilityLevel(Abilities.Evade) : 0;
            int qui = p.Quickness, dex = p.Dexterity;
            double fromAbility = (900 + qui + dex) * level * 5 / 100 / 10.0;
            var b = new Builder("(900 + Qui + Dex) × Evade level × 0.05% + buffs + realm abilities")
                .Line(level > 0 ? $"Evade {level} (Qui {qui}, Dex {dex})" : "No Evade ability", $"{fromAbility:0.0}%");
            return DefenceBonuses(b, p, eProperty.EvadeChance)
                .Note("The base chance, before the attacker's level, number of attackers and so on.")
                .Dto;
        }

        // ParryChanceCalculator
        private static CharacterSheetFormulaDto Parry(GamePlayer p)
        {
            bool hasParry = p.HasSpecialization(Specs.Parry);
            int dex = p.Dexterity;
            int spec = hasParry ? p.GetModifiedSpecLevel(Specs.Parry) : 0;
            double fromSpec = hasParry ? ((dex * 2 - 100) / 4 + (spec - 1) * 5 + 50) / 10.0 : 0;
            var b = new Builder("((Dex × 2 − 100) / 4 + (Parry − 1) × 5 + 50) / 10 + buffs + realm abilities")
                .Line(hasParry ? $"Parry {spec} (Dex {dex})" : "No Parry spec", $"{fromSpec:0.0}%");
            return DefenceBonuses(b, p, eProperty.ParryChance)
                .Note("The base chance, before the attacker's level, number of attackers and so on.")
                .Dto;
        }

        // BlockChanceCalculator
        private static CharacterSheetFormulaDto Block(GamePlayer p)
        {
            int dex = p.Dexterity;
            int spec = p.GetModifiedSpecLevel(Specs.Shields);
            double fromSpec = ((dex * 2 - 100) / 4 + (spec - 1) * 5 + 50) / 10.0;
            return new Builder("((Dex × 2 − 100) / 4 + (Shields − 1) × 5 + 50) / 10 + realm abilities")
                .Line($"Shields {spec} (Dex {dex})", $"{fromSpec:0.0}%")
                .Some("Realm abilities", p.AbilityBonus[eProperty.BlockChance], "%")
                .Note("Only with a shield in hand; before the attacker's level, shield size and number of attackers.")
                .Dto;
        }

        // SpellRangePercentCalculator
        private static CharacterSheetFormulaDto SpellRange(GamePlayer p)
        {
            eProperty prop = eProperty.SpellRange;
            return new Builder("buffs + items − debuffs")
                .Some("Buffs (cap 5%)", Math.Min(5, p.SpecBuffBonusCategory[prop]), "%")
                .Line("Items (cap 10%)", Signed(Math.Min(10, p.ItemBonus[prop])) + "%")
                .Some("Debuffs", -p.DebuffCategory[prop], "%")
                .Dto;
        }

        private static string StatName(eStat stat) => stat switch
        {
            eStat.STR => "Str",
            eStat.CON => "Con",
            eStat.DEX => "Dex",
            eStat.QUI => "Qui",
            eStat.INT => "Int",
            eStat.PIE => "Pie",
            eStat.EMP => "Emp",
            eStat.CHR => "Cha",
            _ => stat.ToString(),
        };
    }
}
