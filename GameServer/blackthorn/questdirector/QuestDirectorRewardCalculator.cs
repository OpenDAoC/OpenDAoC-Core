using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Blackthorn.GS.NpcDirector;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.GS.QuestDirector;

/// <summary>
/// Computes experience="auto" / money="auto" quest rewards from what the quest asks of the player.
///
/// Work is counted in "units": kills of one even-level, non-named mob. Each objective adds units
/// by what it costs to do (a kill weighs its level against the quest's, named and health-scaled
/// targets weigh more, a boss counts the adds it summons; talking and handing in are cheap), the
/// journey between steps adds travel units, and group-sized fights scale the total up. Units are
/// then priced at the quest's minimum level:
///
///   experience = units x the larger of (XP for one mob of minLevel x <see cref="ExperiencePerUnit"/>)
///                and (<see cref="MinLevelSharePerUnit"/> of minLevel's experience span),
///                capped at <see cref="MaxShareOfLevelAt"/> of that span (40%, more below level 20)
///   money      = units x one mob's coin drop at minLevel x <see cref="MoneyPerUnit"/>
///
/// Generated zone tasks pay 3 mob-kills per unit of work; authored quests pay 4 for the story,
/// travel and set pieces around the work. On this server's curve a mob is worth less of a level
/// the higher it is (about 1.2% at 40, 0.4% at 48), so mob-priced units alone shrank from a third
/// of a level at 40 to an eighth at 48; the per-unit level share keeps authored quests near the
/// 20-35% of a level that docs/epic-quest-rewards.md budgets for epics.
///
/// The units are kept on the rewards and experience is priced again for the player's level when
/// they finish, from minLevel up to <see cref="AutoLevelWindow"/> levels above it: each level needs
/// about a third more experience than the last, so a single price at minLevel shrank to a sliver
/// of a level for anyone who came to the quest a few levels late (generated zone tasks are always
/// made at the player's level). Past the window it stays at the top of the window's price.
///
/// Below level 20 a level is only 15-25 kills, so a 40% cap paid a travel-heavy early quest no more
/// than grinding while a zone task paid about twice that; the cap is 80% up to level 15 and slides
/// back to 40% by level 20.
/// </summary>
internal static class QuestDirectorRewardCalculator
{
    private const int EpicQuestRewardYellowsWorth = 2;

    /// <summary>Epic quests, and quests with experience="epic", pay level-scaled yellow-con experience.</summary>
    internal static bool UsesEpicExperience(QuestDirectorDefinition definition) =>
        definition != null && (definition.Rewards.EpicExperience || QuestDirectorNavigationService.IsEpicQuest(definition));

    /// <summary>experience="auto" quests that have been priced: experience follows the player's level.</summary>
    internal static bool UsesAutoExperience(QuestDirectorDefinition definition) =>
        definition != null && !UsesEpicExperience(definition) && definition.Rewards.AutoExperience && definition.Rewards.AutoUnits > 0;

    /// <summary>The reward depends on the player's level (epic or auto experience).</summary>
    internal static bool ScalesWithPlayerLevel(QuestDirectorDefinition definition) =>
        UsesEpicExperience(definition) || UsesAutoExperience(definition);

    internal static long GetExperience(GamePlayer player, QuestDirectorDefinition definition)
    {
        if (definition == null)
            return 0;

        if (!ScalesWithPlayerLevel(definition) || player == null)
            return definition.Rewards.Experience;

        return GetExperienceForLevel(definition, player.Level);
    }

    internal static long GetExperienceForLevel(QuestDirectorDefinition definition, int playerLevel)
    {
        if (definition == null)
            return 0;

        if (UsesAutoExperience(definition))
            return PriceExperience(definition.Rewards.AutoUnits, AutoPriceLevel(definition.MinLevel, playerLevel), DefaultMobExperience, DefaultLevelSpan);

        if (!UsesEpicExperience(definition))
            return definition.Rewards.Experience;

        long yellowExperience = GetExperienceForLiving(playerLevel);
        return CalculateEpicReward(playerLevel, yellowExperience, EpicQuestRewardYellowsWorth);
    }

    internal static long CalculateEpicReward(int level, long yellowExperience, int yellowsWorth)
    {
        if (level <= 0 || yellowExperience <= 0 || yellowsWorth <= 0)
            return 0;

        return checked((long)level * yellowExperience * yellowsWorth);
    }

    private static long GetExperienceForLiving(int level)
    {
        try
        {
            return GameServer.ServerRules.GetExperienceForLiving(level);
        }
        catch (NullReferenceException)
        {
            level = Math.Max(0, level);
            return level < GameLiving.XPForLiving.Length
                ? GameLiving.XPForLiving[level]
                : 0;
        }
    }

    public const double ExperiencePerUnit = 4;
    public const double MoneyPerUnit = 2;
    public const double MaxShareOfLevel = 0.40;
    public const double LowLevelMaxShareOfLevel = 0.80;
    public const int LowLevelCapFullUntil = 15;
    public const int LowLevelCapEndsAt = 20;
    public const double MinLevelSharePerUnit = 0.01;
    public const double GroupMultiplier = 1.25;
    /// <summary>Levels above minLevel that auto experience still follows (ZoneTaskGen offers its tasks up to 4 over).</summary>
    public const int AutoLevelWindow = 4;

    private const double LevelFactorPerLevel = 0.12;
    private const double MinLevelFactor = 0.4;
    private const double MaxLevelFactor = 2.5;
    private const double NamedWeight = 3;
    private const int GroupLevelGap = 5;
    private const int GroupHealthMultiplier = 4;
    private const double TravelUnitsPerDistance = 1.0 / 8000;
    private const double MaxTravelUnitsPerLeg = 4;
    private const double RegionChangeUnits = 3;

    /// <summary>What the calculator needs to know about an NPC or mob a quest names.</summary>
    public sealed record Target(string Name, int Level, bool Named, int HealthMultiplier, ushort RegionId, int X, int Y,
        IReadOnlyList<(string DefinitionId, int Count)> Summons);

    public sealed record Result(double WorkUnits, double TravelUnits, bool Group, long Experience, long Money, IReadOnlyList<string> Lines)
    {
        /// <summary>Work plus travel, with the group multiplier applied: what experience is priced from.</summary>
        public double Units { get; init; }
    }

    /// <summary>Resolves an id (or a name when <c>byName</c>) to a target; null when unknown.</summary>
    public delegate Target Lookup(string idOrName, bool byName);

    public static Result Calculate(QuestDirectorDefinition quest, Lookup lookup = null, Func<int, long> mobExperience = null,
        Func<int, long> levelSpan = null, double moneyDrop = -1)
    {
        lookup ??= WorldLookup;
        mobExperience ??= DefaultMobExperience;
        levelSpan ??= DefaultLevelSpan;
        if (moneyDrop < 0) moneyDrop = DOL.GS.ServerProperties.Properties.MONEY_DROP;

        int level = Math.Clamp(quest.MinLevel, 1, 50);
        List<string> lines = new();
        double work = 0, travel = 0;
        bool group = false;
        Target previous = SafeLookup(lookup, quest.StartNpcId, false);

        // Anything the quest itself spawns and the player must fight (timed-hold waves, ambushes,
        // adds from a choice) is work too; a spawn that is also a kill target is already priced.
        HashSet<string> killTargets = new(quest.Steps.SelectMany(step => step.Objectives)
            .Where(objective => objective.Type is "kill" or "encounter" && !string.IsNullOrWhiteSpace(objective.Target))
            .Select(objective => objective.Target), StringComparer.OrdinalIgnoreCase);

        foreach (QuestDirectorStep step in quest.Steps)
        {
            List<(double Units, Target Where, string Line)> objectives = step.Objectives
                .Select(objective => Price(objective, level, lookup, ref group))
                .OrderBy(priced => priced.Units)
                .ToList();
            int required = Math.Clamp(step.RequiredObjectives, 0, objectives.Count);
            // "Any N of M": the player does the cheapest N.
            List<(double Units, Target Where, string Line)> done = required < objectives.Count ? objectives.Take(required).ToList() : objectives;
            double stepUnits = done.Sum(priced => priced.Units);
            double spawnUnits = 0;
            foreach ((string definitionId, int count) in StepSpawns(step))
            {
                if (killTargets.Contains(definitionId)) continue;
                // Friendly or passive spawns (a freed hero, an ally holding a rite) are not fights.
                if (IsPassiveDirectorNpc(definitionId)) continue;
                spawnUnits += count * KillWeight(SafeLookup(lookup, definitionId, false), level, lookup, ref group);
            }
            if (spawnUnits > 0)
                done.Add((spawnUnits, null, $"spawned foes @{spawnUnits:0.##}"));
            stepUnits += spawnUnits;
            work += stepUnits;

            Target where = done.Select(priced => priced.Where).FirstOrDefault(target => target != null && target.RegionId != 0);
            double leg = Leg(previous, where);
            travel += leg;
            if (where != null) previous = where;

            lines.Add($"{step.Id}: {stepUnits:0.##} units{(leg > 0 ? $" + {leg:0.##} travel" : "")} ({string.Join("; ", done.Select(priced => priced.Line))})");
        }

        // The walk back to the giver when the last step is somewhere else.
        double home = Leg(previous, SafeLookup(lookup, quest.StartNpcId, false));
        if (home > 0)
        {
            travel += home;
            lines.Add($"return to giver: {home:0.##} travel");
        }

        double units = (work + travel) * (group ? GroupMultiplier : 1);
        long span = levelSpan(level);
        long experience = PriceExperience(units, level, mobExperience, levelSpan);
        long money = (long)(units * MobCoinDrop(level) * moneyDrop * MoneyPerUnit);
        lines.Add($"total {work:0.##} work + {travel:0.##} travel{(group ? $", x{GroupMultiplier} group" : "")} = {units:0.##} units at level {level}: " +
            $"{experience.ToString("N0", CultureInfo.InvariantCulture)} xp ({(span > 0 ? 100.0 * experience / span : 0):0.#}% of the level), {money} copper");
        for (int playerLevel = level + 1; playerLevel <= Math.Min(50, level + AutoLevelWindow); playerLevel++)
        {
            long atLevel = PriceExperience(units, playerLevel, mobExperience, levelSpan);
            lines.Add($"  finished at level {playerLevel}: {atLevel.ToString("N0", CultureInfo.InvariantCulture)} xp ({100.0 * atLevel / Math.Max(1, levelSpan(playerLevel)):0.#}% of the level)");
        }
        return new Result(work, travel, group, experience, money, lines) { Units = units };
    }

    /// <summary>The level auto experience is priced at for a player: their own, within minLevel..minLevel+window.</summary>
    public static int AutoPriceLevel(int minLevel, int playerLevel)
    {
        int low = Math.Clamp(minLevel, 1, 50);
        return Math.Clamp(playerLevel, low, Math.Min(50, low + AutoLevelWindow));
    }

    /// <summary>Units of work priced at a level: the larger of the mob and level-share rates, capped.</summary>
    public static long PriceExperience(double units, int level, Func<int, long> mobExperience, Func<int, long> levelSpan)
    {
        if (units <= 0) return 0;
        level = Math.Clamp(level, 1, 50);
        long span = levelSpan(level);
        double perUnit = Math.Max(mobExperience(level) * ExperiencePerUnit, span * MinLevelSharePerUnit);
        long experience = (long)(units * perUnit);
        long cap = (long)(span * MaxShareOfLevelAt(level));
        return cap > 0 ? Math.Min(experience, cap) : experience;
    }

    /// <summary>The cap on auto experience as a share of the level: 80% to level 15, sliding to 40% at 20.</summary>
    public static double MaxShareOfLevelAt(int level)
    {
        if (level <= LowLevelCapFullUntil) return LowLevelMaxShareOfLevel;
        if (level >= LowLevelCapEndsAt) return MaxShareOfLevel;
        double t = (level - LowLevelCapFullUntil) / (double)(LowLevelCapEndsAt - LowLevelCapFullUntil);
        return LowLevelMaxShareOfLevel + (MaxShareOfLevel - LowLevelMaxShareOfLevel) * t;
    }

    private static long DefaultMobExperience(int level) => GetExperienceForLiving(level);

    // Level 50 has no real next level: the table's last entry is a placeholder, so price it as level 49.
    private static long DefaultLevelSpan(int level)
    {
        level = Math.Min(level, GamePlayer.MAX_LEVEL - 1);
        return GamePlayer.GetExperienceAmountForLevel(level) - GamePlayer.GetExperienceAmountForLevel(level - 1);
    }

    /// <summary>The rewards with any "auto" amount filled in; the rest untouched.</summary>
    public static QuestDirectorRewards Apply(QuestDirectorDefinition quest, Result result)
    {
        QuestDirectorRewards rewards = quest.Rewards;
        return rewards with
        {
            Experience = rewards.AutoExperience ? result.Experience : rewards.Experience,
            AutoUnits = rewards.AutoExperience ? result.Units : 0,
            Money = rewards.AutoMoney ? result.Money : rewards.Money,
        };
    }

    private static (double Units, Target Where, string Line) Price(QuestDirectorObjective objective, int level, Lookup lookup, ref bool group)
    {
        int count = Math.Max(1, objective.Count);
        bool byName = string.Equals(objective.Match, "name", StringComparison.OrdinalIgnoreCase);
        switch (objective.Type.ToLowerInvariant())
        {
            case "kill":
            case "encounter":
            {
                Target target = string.IsNullOrWhiteSpace(objective.Target) ? null : SafeLookup(lookup, objective.Target, byName);
                double each = KillWeight(target, level, lookup, ref group);
                return (count * each, target, $"{count}x {target?.Name ?? objective.Target ?? "any mob"} @{each:0.##}");
            }
            case "interact-npc":
            case "interact-object":
                return (0.5, SafeLookup(lookup, objective.Target, byName), $"talk {objective.Target}");
            case "whisper-npc":
                // A whisper is the player choosing what to say: riddles, testimony, haggling.
                return (1, SafeLookup(lookup, objective.Target, byName), $"answer {objective.Target}");
            case "deliver-item":
                return (1, SafeLookup(lookup, objective.Target, false), $"deliver to {objective.Target}");
            case "use-item":
            case "use-command":
            case "equip-item":
                return (0.5, null, objective.Type);
            case "collect-item":
                return (count, null, $"collect {count}");
            case "enter-area":
                return (2, null, "explore");
            case "timer":
                return (Math.Max(0.5, objective.DurationMs / 60000.0), null, "timer");
            default:
                return (0, null, objective.Type);
        }
    }

    /// <summary>
    /// One kill: its level against the quest's, x3 if named, x its health multiplier, plus every
    /// add its own cues or events summon. Group-sized fights flag the quest for the group multiplier.
    /// </summary>
    private static double KillWeight(Target target, int level, Lookup lookup, ref bool group, int depth = 0)
    {
        if (target == null) return 1;
        double weight = LevelFactor(target.Level, level) * (target.Named ? NamedWeight : 1) * Math.Max(1, target.HealthMultiplier);
        if (target.Level >= level + GroupLevelGap || target.HealthMultiplier >= GroupHealthMultiplier) group = true;
        if (depth < 2)
        {
            foreach ((string definitionId, int count) in target.Summons)
                weight += count * KillWeight(SafeLookup(lookup, definitionId, false), level, lookup, ref group, depth + 1);
        }

        return weight;
    }

    private static bool IsPassiveDirectorNpc(string definitionId)
    {
        try
        {
            return NpcDirectorRegistry.TryGetById(definitionId, out NpcDirectorDefinition definition)
                && (definition.Passive || definition.Realm != 0);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Director NPCs a step spawns: quest actions and its NPC behaviours' event actions.</summary>
    private static IEnumerable<(string DefinitionId, int Count)> StepSpawns(QuestDirectorStep step)
    {
        foreach (QuestDirectorAction action in step.OnStart.Concat(step.OnComplete).Concat(step.OnProgress))
            if (string.Equals(action.Type, "spawn-npc-director", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(action.Target))
                yield return (action.Target, Math.Max(1, action.Amount));

        foreach (QuestDirectorNpcBehavior behavior in step.NpcBehaviors)
            foreach (var e in behavior.Events)
                foreach (var action in e.Actions)
                    if (action.Type == NpcDirectorActionType.SpawnNpcDirector && !string.IsNullOrWhiteSpace(action.Value))
                        yield return (action.Value, Math.Max(1, action.Number));
    }

    public static double LevelFactor(int targetLevel, int questLevel) =>
        Math.Clamp(1 + LevelFactorPerLevel * (targetLevel - questLevel), MinLevelFactor, MaxLevelFactor);

    private static double Leg(Target from, Target to)
    {
        // Region 0: no fixed place (a summoned encounter), so the journey is the previous leg's.
        if (from == null || to == null || from.RegionId == 0 || to.RegionId == 0) return 0;
        if (from.RegionId != to.RegionId) return RegionChangeUnits;
        double distance = Math.Sqrt(Math.Pow(from.X - to.X, 2) + Math.Pow(from.Y - to.Y, 2));
        return Math.Min(MaxTravelUnitsPerLeg, distance * TravelUnitsPerDistance);
    }

    /// <summary>A mob's base coin drop at a level, as ZoneTaskGen prices a kill.</summary>
    public static long MobCoinDrop(int level)
    {
        int moneyLevel = Math.Max(1, level + 1);
        return 2 + ((moneyLevel * moneyLevel * moneyLevel) >> 3);
    }

    private static Target SafeLookup(Lookup lookup, string idOrName, bool byName)
    {
        if (string.IsNullOrWhiteSpace(idOrName)) return null;
        try
        {
            return lookup(idOrName, byName);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>NPC Director definitions first, then the mob table by Mob_ID or by name.</summary>
    public static Target WorldLookup(string idOrName, bool byName)
    {
        if (!byName && NpcDirectorRegistry.TryGetById(idOrName, out NpcDirectorDefinition director))
        {
            List<(string, int)> summons = director.Cues.SelectMany(cue => cue.Actions)
                .Concat(director.Events.SelectMany(e => e.Actions))
                .Where(action => action.Type == NpcDirectorActionType.SpawnNpcDirector && !string.IsNullOrWhiteSpace(action.Value))
                .Select(action => (action.Value, Math.Max(1, action.Number)))
                .ToList();
            return new Target(director.Name, director.Level, false, Math.Max(1, director.HealthMultiplier),
                director.Spawn?.RegionId ?? 0, director.Spawn?.X ?? 0, director.Spawn?.Y ?? 0, summons);
        }

        DbMob mob = byName
            ? DOLDB<DbMob>.SelectObject(DB.Column("Name").IsEqualTo(idOrName))
            : GameServer.Database.FindObjectByKey<DbMob>(idOrName);
        return mob == null
            ? null
            : new Target(mob.Name, mob.Level, mob.IsNamed, 1, mob.Region, mob.X, mob.Y, Array.Empty<(string, int)>());
    }
}
