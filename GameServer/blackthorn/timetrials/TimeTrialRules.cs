using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace DOL.GS
{
    /// <summary>Parsed once when definitions load; no JSON processing in combat.</summary>
    public sealed class TimeTrialRules
    {
        public static IReadOnlyList<string> SupportedObjectives { get; } = Array.AsReadOnly(new[] { "kill_all_mobs", "kill_count", "wave_survival" });
        public int MinPlayers { get; set; } = 1;
        public int MaxPlayers { get; set; } = 8;
        public int MinLevel { get; set; } = 1;
        public int MobLevel { get; set; }
        public int MobLevelBonus { get; set; }
        // Share of a clear or timed trial's ordinary monsters to clone (1-100); named ones are always kept.
        public int MobKeepPercent { get; set; } = 100;
        public TimeTrialPosition EntryPosition { get; set; }
        public int TimeLimitSeconds { get; set; }
        public int DeathExplosionDamage { get; set; }
        public int DeathExplosionRadius { get; set; } = 300;
        public string ObjectiveNameContains { get; set; }
        public int WaveCount { get; set; } = 10;
        // Replaces one ordinary mob per wave, preserving wave scoring/population.
        public string[] WaveBossDirectorIds { get; set; } = Array.Empty<string>();
        public int WaveInitialMobs { get; set; } = 3;
        public int WaveMobsAdded { get; set; } = 1;
        public int WaveLevelIncrease { get; set; } = 1;
        public int WaveBreakSeconds { get; set; } = 15;
        public int WavePreparationSeconds { get; set; } = 30;
        // Explicit arena positions are required for wave trials; no guessed safe spawn.
        public TimeTrialPosition WaveEntry { get; set; }
        public TimeTrialPosition WaveSpawn { get; set; }
        // Seconds for clear trials; kills for timed trials; cleared waves for survival.
        public int Gold { get; set; }
        public int Silver { get; set; }
        public int Bronze { get; set; }
        public int MissingMobPenaltySeconds { get; set; } = 300;
        [JsonIgnore]
        public string ParseError { get; private set; }

        public static TimeTrialRules Parse(string json)
        {
            try
            {
                return string.IsNullOrWhiteSpace(json) ? new() : JsonConvert.DeserializeObject<TimeTrialRules>(json)
                    ?? new TimeTrialRules { ParseError = "Rules must be a JSON object." };
            }
            catch (JsonException)
            {
                return new TimeTrialRules { ParseError = "Invalid Time Trial rules JSON." };
            }
        }

        public bool TryValidate(string objective, out string error)
        {
            error = ParseError;
            if (error != null) return false;
            if (WaveBossDirectorIds == null || WaveBossDirectorIds.Length > 100)
            {
                error = "Wave boss IDs must be an array of at most 100 director IDs.";
                return false;
            }
            for (int i = 0; i < WaveBossDirectorIds.Length; i++)
                if (string.IsNullOrWhiteSpace(WaveBossDirectorIds[i]) || objective != "wave_survival")
                {
                    error = "Wave boss IDs must be nonempty and are only supported for wave survival.";
                    return false;
                }
            if (objective != "kill_all_mobs" && objective != "kill_count" && objective != "wave_survival")
                error = "Unsupported Time Trial objective.";
            else if (MinPlayers < 1 || MaxPlayers > 8 || MinPlayers > MaxPlayers || MinLevel < 1 || MinLevel > 50)
                error = "Invalid Time Trial player limits.";
            else if (MobLevel < 0 || MobLevel > 65)
                error = "Mob level must be zero (source level) or 1-65.";
            else if (MobLevelBonus < 0 || MobLevelBonus > 65)
                error = "Mob level bonus must be between 0 and 65.";
            else if (MobKeepPercent < 1 || MobKeepPercent > 100)
                error = "The share of monsters to keep must be between 1 and 100 percent.";
            else if (EntryPosition != null && !EntryPosition.IsValid)
                error = "The trial entry position must have valid coordinates and heading.";
            else if (MissingMobPenaltySeconds < 1 || MissingMobPenaltySeconds > 3600)
                error = "The missing-mob penalty must be between 1 and 3600 seconds per mob.";
            else if (TimeLimitSeconds < 0 || TimeLimitSeconds > 86400 || (objective != "kill_all_mobs" && TimeLimitSeconds == 0))
                error = "Kill-count and wave trials require a positive time limit of at most one day.";
            else if (objective == "wave_survival" && (WaveCount < 1 || WaveCount > 100
                || WaveInitialMobs < 1 || WaveMobsAdded < 0 || WaveMobsAdded > 64
                || WaveInitialMobs + (long)(WaveCount - 1) * WaveMobsAdded > 64
                || WaveLevelIncrease < 0 || WaveLevelIncrease > 10
                || WaveBreakSeconds < 1 || WaveBreakSeconds > 300
                || WavePreparationSeconds < 5 || WavePreparationSeconds > 300
                || WavePreparationSeconds >= TimeLimitSeconds
                || WaveEntry == null || WaveSpawn == null || !WaveEntry.IsValid || !WaveSpawn.IsValid
                || string.IsNullOrWhiteSpace(ObjectiveNameContains)))
                error = "Wave trials need explicit entry/spawn positions and a mob filter, 1-100 waves of at most 64 mobs, and valid preparation/break settings.";
            else if (DeathExplosionDamage < 0 || DeathExplosionDamage > 10000 || DeathExplosionRadius < 1 || DeathExplosionRadius > 4096)
                error = "Invalid Time Trial explosion settings.";
            else if (Gold != 0 || Silver != 0 || Bronze != 0)
            {
                if (Gold <= 0 || Silver <= 0 || Bronze <= 0 || (objective != "kill_all_mobs"
                    ? Gold < Silver || Silver < Bronze : Gold > Silver || Silver > Bronze))
                    error = "Medal thresholds must be positive and ordered from gold to bronze.";
                else if (objective == "kill_all_mobs" && TimeLimitSeconds > 0 && Bronze > TimeLimitSeconds)
                    error = "Bronze must be attainable before the time limit.";
                else if (objective == "wave_survival" && Gold > WaveCount)
                    error = "Gold cannot require more waves than the trial contains.";
            }
            return error == null;
        }

        public string GetMedal(string objective, long milliseconds, int kills, int wavesCompleted = 0)
        {
            if (Gold <= 0 || Silver <= 0 || Bronze <= 0) return "None";
            if (objective != "kill_all_mobs")
            {
                int score = objective == "wave_survival" ? wavesCompleted : kills;
                return score >= Gold ? "Gold" : score >= Silver ? "Silver" : score >= Bronze ? "Bronze" : "None";
            }
            return milliseconds <= Gold * 1000L ? "Gold" : milliseconds <= Silver * 1000L ? "Silver"
                : milliseconds <= Bronze * 1000L ? "Bronze" : "None";
        }

        public int GetWaveMobCount(int wave) => WaveInitialMobs + (wave - 1) * WaveMobsAdded;
        public string GetWaveBossDirectorId(int wave) => WaveBossDirectorIds.Length == 0 ? null
            : WaveBossDirectorIds[(wave - 1) % WaveBossDirectorIds.Length];

        public byte GetMobLevel(int sourceLevel) => (byte)Math.Clamp(
            (MobLevel > 0 ? MobLevel : sourceLevel) + MobLevelBonus, 1, 65);

        public byte GetWaveMobLevel(int sourceLevel, int wave) => (byte)Math.Min(65,
            GetMobLevel(sourceLevel) + (wave - 1) * WaveLevelIncrease);

        public string Describe(string objective) => objective == "wave_survival"
            ? $"Survive {WaveCount} escalating waves. A group wipe ends the run; {WaveBreakSeconds}s between waves. Limit: {TimeLimitSeconds}s."
            : objective == "kill_count"
            ? $"Defeat as many objective monsters as possible in {TimeLimitSeconds} seconds."
            : "Defeat every objective monster as quickly as possible.";
    }

    public sealed class TimeTrialPosition
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Z { get; set; }
        public ushort Heading { get; set; }
        [JsonIgnore]
        public bool IsValid => X > 0 && Y > 0 && Z >= 0 && Heading < 4096;
    }
}
