using System.Collections.Generic;

namespace DOL.GS
{
    public sealed record TimeTrialMechanic(string Label, string Description);

    /// <summary>
    /// Player-facing explanations of a trial's special rules, built from the same
    /// settings the service enforces so the window never drifts from the rules.
    /// </summary>
    public static class TimeTrialMechanics
    {
        public static List<TimeTrialMechanic> Describe(TimeTrialDefinition definition)
        {
            TimeTrialRules rules = definition.Rules;
            string objective = definition.ObjectiveType;
            bool wave = objective == "wave_survival";
            List<TimeTrialMechanic> mechanics = new();

            if (definition.MeleeCleaveRadius > 0)
                mechanics.Add(new($"Melee cleave {definition.MeleeCleaveRadius}",
                    $"When your melee attack hits an objective monster, every other objective monster within {definition.MeleeCleaveRadius} units of you takes the same damage. Your pets' melee hits cleave the same way. Misses, blocks and parries do not cleave. Spells and ranged attacks never cleave."));

            if (rules.MobLevel > 0)
                mechanics.Add(new($"Monsters level {rules.GetMobLevel(rules.MobLevel)}",
                    $"Monsters use level {rules.MobLevel}"
                    + (rules.MobLevelBonus > 0 ? $" plus a {rules.MobLevelBonus}-level bonus, capped at 65." : ".")
                    + " Your own level is not changed."));
            else if (rules.MobLevelBonus > 0)
                mechanics.Add(new($"Monsters +{rules.MobLevelBonus} levels",
                    $"Every monster is {rules.MobLevelBonus} levels higher than usual, up to level 65. Your own level is not changed."));

            if (!wave && !string.IsNullOrWhiteSpace(rules.ObjectiveNameContains))
                mechanics.Add(new("Marked targets",
                    $"Only monsters whose names contain \"{rules.ObjectiveNameContains}\" count toward the objective. Other monsters in the zone are still hostile."));

            if (rules.DeathExplosionDamage > 0)
                mechanics.Add(new("Death explosions",
                    $"When an objective monster dies, it deals {rules.DeathExplosionDamage} body damage to every participant within {rules.DeathExplosionRadius} units of it. Spread out before the killing blow."));

            if (rules.TimeLimitSeconds > 0)
            {
                string limit = FormatSeconds(rules.TimeLimitSeconds);
                mechanics.Add(new($"Time limit {limit}", objective switch
                {
                    "kill_count" => $"The run ends after {limit}. Your score is the number of objective monsters killed.",
                    "wave_survival" => $"The run ends after {limit}, counted from entry, including preparation. The waves cleared by then are your score.",
                    _ => $"Clear every objective monster within {limit} of entering. Otherwise the run ends without a result."
                }));
            }

            if (objective == "kill_all_mobs")
                mechanics.Add(new($"Finish early +{FormatSeconds(rules.MissingMobPenaltySeconds)}",
                    $"If your group can't find the last monsters, the leader can use /timetrial finish. Each remaining monster adds {rules.MissingMobPenaltySeconds} seconds to your time, and the penalised time counts for medals and ranking."));

            if (wave)
            {
                int finalMobs = rules.GetWaveMobCount(rules.WaveCount);
                mechanics.Add(new($"{rules.WaveCount} waves",
                    $"Wave 1 has {rules.WaveInitialMobs} enemies and each wave adds {rules.WaveMobsAdded}, up to {finalMobs} in wave {rules.WaveCount}."
                    + (rules.WaveLevelIncrease > 0 ? $" Enemies gain {rules.WaveLevelIncrease} level{(rules.WaveLevelIncrease == 1 ? "" : "s")} each wave, up to level 65." : string.Empty)
                    + " Enemies run straight at your group."));
                mechanics.Add(new($"{rules.WavePreparationSeconds}s to prepare",
                    $"After everyone arrives you have {rules.WavePreparationSeconds} seconds before wave 1. Once a wave is fully cleared, the next one starts {rules.WaveBreakSeconds} seconds later."));
                mechanics.Add(new("Wipe ends the run",
                    "If nobody in your group is alive in the arena, the run ends and the waves cleared so far are your score. You can resurrect fallen members between and during waves."));
                if (rules.WaveBossDirectorIds.Length > 0)
                    mechanics.Add(new("Wave bosses",
                        "Each wave, one enemy is replaced by a boss with its own attacks. Watch for its warnings: ground markings, targeted players and summons."));
            }

            return mechanics;
        }

        // 300 -> "5:00", 3725 -> "1:02:05".
        public static string FormatSeconds(int seconds)
        {
            System.TimeSpan time = System.TimeSpan.FromSeconds(seconds);
            return time.TotalHours >= 1
                ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
                : $"{time.Minutes}:{time.Seconds:00}";
        }
    }
}
