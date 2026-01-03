using DOL.GS;
using DOL.GS.Spells;
using System;
using System.Collections.Generic;

namespace Blackthorn.GS
{
    public static class EchoBuffManager
    {
        // Dictionaries to cache spells per player level
        private static readonly Dictionary<byte, Spell> PowerRegenBuffs = new();
        private static readonly Dictionary<byte, Spell> HealthRegenBuffs = new();
        private static readonly Dictionary<byte, Spell> DamageAddBuffs = new();
        private static readonly Dictionary<byte, Spell> LifetapProcBuffs = new();
        private static readonly Dictionary<byte, Spell> DamageShieldBuffs = new();

        // ----------------- POWER REGEN -----------------
        public static void GivePowerRegenBuff(GameNPC caster, GamePlayer player)
        {
            Spell spell = GetOrCreatePowerRegenBuff(player);
            caster.CastSpell(spell, SkillBase.GetSpellLine(GlobalSpellsLines.Lost_Soul));
        }

        private static Spell GetOrCreatePowerRegenBuff(GamePlayer player)
        {
            if (PowerRegenBuffs.TryGetValue(player.LevelToUse, out var cached))
                return cached;

            var dbSpell = new DOL.Database.DbSpell
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Value = Math.Max(1, player.LevelToUse / 10),
                ClientEffect = 980,
                Icon = 980,
                Name = "Echo's Serenity",
                Range = 1500,
                SpellID = 99002,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.PowerOverTime.ToString(),
                Uninterruptible = true,
                MoveCast = true
            };

            var spell = new Spell(dbSpell, player.Level);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, spell);
            return PowerRegenBuffs[player.LevelToUse] = spell;
        }

        // ----------------- HEALTH REGEN -----------------
        public static void GiveHealthRegenBuff(GameNPC caster, GamePlayer player)
        {
            Spell spell = GetOrCreateHealthRegenBuff(player);
            caster.CastSpell(spell, SkillBase.GetSpellLine(GlobalSpellsLines.Lost_Soul));
        }

        private static Spell GetOrCreateHealthRegenBuff(GamePlayer player)
        {
            if (HealthRegenBuffs.TryGetValue(player.LevelToUse, out var cached))
                return cached;

            var dbSpell = new DOL.Database.DbSpell
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Value = Math.Max(2, player.LevelToUse / 3),
                Frequency = 20,
                ClientEffect = 4915,
                Icon = 4915,
                Name = "Echo's Emendation",
                Range = 1500,
                SpellID = 99003,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.HealthRegenBuff.ToString(),
                Uninterruptible = true,
                MoveCast = true
            };

            var spell = new Spell(dbSpell, player.Level);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, spell);
            return HealthRegenBuffs[player.LevelToUse] = spell;
        }

        // ----------------- DAMAGE ADD -----------------
        public static void GiveDamageAddBuff(GameNPC caster, GamePlayer player)
        {
            Spell spell = GetOrCreateDamageAddBuff(player);
            caster.CastSpell(spell, SkillBase.GetSpellLine(GlobalSpellsLines.Lost_Soul));
        }

        private static Spell GetOrCreateDamageAddBuff(GamePlayer player)
        {
            if (DamageAddBuffs.TryGetValue(player.LevelToUse, out var cached))
                return cached;

            var dbSpell = new DOL.Database.DbSpell
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Damage = Math.Max(2, player.LevelToUse / 5),
                ClientEffect = 18,
                Icon = 18,
                Name = "Echo's Fury",
                Range = 1500,
                SpellID = 99001,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.DamageAdd.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Uninterruptible = true,
                MoveCast = true
            };

            var spell = new Spell(dbSpell, player.Level);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, spell);
            return DamageAddBuffs[player.LevelToUse] = spell;
        }

        // ----------------- LIFETAP PROC -----------------
        public static void GiveLifetapBuff(GameNPC caster, GamePlayer player)
        {
            Spell spell = GetOrCreateLifetapProcBuff(player);
            caster.CastSpell(spell, SkillBase.GetSpellLine(GlobalSpellsLines.Lost_Soul));
        }

        private static Spell GetOrCreateLifetapProcBuff(GamePlayer player)
        {
            if (LifetapProcBuffs.TryGetValue(player.LevelToUse, out var cached))
                return cached;

            // Create the actual proc spell first
            Spell procSpell = GetOrCreateLifetapProcSpell(player);

            var dbSpell = new DOL.Database.DbSpell
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Value = 30,                // Proc chance %
                SubSpellID = procSpell.ID,
                ClientEffect = 9626,
                Icon = 9626,
                Name = "Echo's Siphon",
                SpellID = 99006,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.Buff.ToString(),
                Uninterruptible = true,
                MoveCast = true
            };

            var spell = new Spell(dbSpell, player.Level);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, spell);
            return LifetapProcBuffs[player.LevelToUse] = spell;
        }

        private static readonly Dictionary<byte, Spell> LifetapProcSpells = new();
        private static Spell GetOrCreateLifetapProcSpell(GamePlayer player)
        {
            if (LifetapProcSpells.TryGetValue(player.LevelToUse, out var cached))
                return cached;

            var procSpell = new DOL.Database.DbSpell
            {
                AllowAdd = false,
                CastTime = 0,
                Duration = 0,
                Value = 10 + player.Level,
                Icon = 9626,
                Name = "Echo's Siphon Proc",
                SpellID = 99007,
                Target = eSpellTarget.ENEMY.ToString(),
                Type = eSpellType.Lifedrain.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Range = 1500,
                Uninterruptible = true
            };

            var spell = new Spell(procSpell, player.Level);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, spell);
            return LifetapProcSpells[player.LevelToUse] = spell;
        }

        // ----------------- DAMAGE SHIELD -----------------
        public static void GiveDamageShield(GameNPC caster, GamePlayer player)
        {
            Spell spell = GetOrCreateDamageShield(player);
            caster.CastSpell(spell, SkillBase.GetSpellLine(GlobalSpellsLines.Lost_Soul));
        }

        private static Spell GetOrCreateDamageShield(GamePlayer player)
        {
            if (DamageShieldBuffs.TryGetValue(player.LevelToUse, out var cached))
                return cached;

            double damageAmount = Math.Max(2, player.LevelToUse / 5.0);

            var dbSpell = new DOL.Database.DbSpell
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Damage = damageAmount,
                ClientEffect = 5277,
                Icon = 5277,
                Name = "Echo's Thorn",
                SpellID = 99008,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.DamageShield.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Uninterruptible = true,
                MoveCast = true
            };

            var spell = new Spell(dbSpell, player.Level);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, spell);
            return DamageShieldBuffs[player.LevelToUse] = spell;
        }
    }
}
