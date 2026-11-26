using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Blackthorn.GS.NpcDirector;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;

namespace Blackthorn.GS.QuestDirector;

/// <summary>
/// Computes experience="auto" / money="auto" quest rewards from what the quest asks of the player.
///
/// Work is counted in "units": kills of one even-level, non-named mob. Each objective adds units
/// by what it costs to do (a kill weighs its level against the quest's, named and health-scaled
/// targets weigh more, a boss counts the adds it summons; talking and handing in are cheap), the
/// journey between steps adds travel units (the /travel planner's quickest route with every
/// teleport unlocked, one unit per <see cref="TravelSecondsPerUnit"/> seconds), and group-sized
/// fights scale the total up. Units are then priced at the quest's minimum level:
///
///   experience = units x XP for one mob of minLevel x <see cref="ExperiencePerUnit"/>,
///                capped at <see cref="MaxShareOfLevelAt"/> of that span (40%, more below level 20)
///   money      = units x one mob's coin drop at minLevel x <see cref="MoneyPerUnit"/>
///
/// The rates are low enough that most quests from level 20 up stay under the cap, so the reward
/// follows how many monsters the quest asks for and how long its journeys take (4 mobs a unit put
/// nearly every quest below 35 on the cap, whatever it asked). Work is paid in mob kills only:
/// a level share per unit (1.25% of a level) was dropped because a mob kill is a shrinking share
/// of a level (0.3% at 40, 0.09% at 50), so it paid level 45-50 quests up to 14 kills a unit and
/// put nearly all of them on the cap.
///
/// The units are kept on the rewards and experience is priced again for the player's level when
/// they finish, from minLevel up to <see cref="AutoLevelWindow"/> levels above it: each level needs
/// about a third more experience than the last, so a single price at minLevel shrank to a sliver
/// of a level for anyone who came to the quest a few levels late (generated zone tasks are always
/// made at the player's level). Past the window it stays at the top of the window's price.
///
/// Below level 20 a level is only 15-25 kills, so a 40% cap paid a travel-heavy early quest no more
/// than grinding while a zone task paid about twice that; the cap is 60% up to level 15 and slides
/// back to 40% by level 20.
///
/// Most quests reach the cap, so the cap also follows how much of the quest is fighting: a quest
/// with <see cref="FullCapFightUnits"/> or more units of kills and quest-spawned foes gets the whole
/// cap, one with no fighting at all (talking, deliveries, travel) half of it.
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
            return PriceExperience(definition.Rewards.AutoUnits, definition.Rewards.AutoFightUnits, AutoPriceLevel(definition.MinLevel, playerLevel), DefaultMobExperience, DefaultLevelSpan);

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

    public const double ExperiencePerUnit = 1.5;
    public const double MoneyPerUnit = 2;
    public const double MaxShareOfLevel = 0.40;
    public const double LowLevelMaxShareOfLevel = 0.60;
    /// <summary>Units of fighting (kills, quest-spawned foes) a quest needs for the whole cap.</summary>
    public const double FullCapFightUnits = 6;
    /// <summary>Share of the cap a quest with no fighting gets.</summary>
    public const double NoFightCapShare = 0.5;
    public const int LowLevelCapFullUntil = 15;
    public const int LowLevelCapEndsAt = 20;
    public const double GroupMultiplier = 1.25;
    /// <summary>Design rule: a quest (or generated task) has between these many units per level of its minimum level.</summary>
    public const double MinUnitsPerLevel = 1.3;
    public const double MaxUnitsPerLevel = 2.2;
    /// <summary>Levels above minLevel that auto experience still follows (ZoneTaskGen offers its tasks up to 4 over).</summary>
    public const int AutoLevelWindow = 4;

    private const double LevelFactorPerLevel = 0.12;
    private const double MinLevelFactor = 0.4;
    private const double MaxLevelFactor = 2.5;
    private const double NamedWeight = 3;
    private const int GroupLevelGap = 5;
    private const int GroupHealthMultiplier = 4;
    /// <summary>Seconds of travel worth one unit: about one kill with its downtime.</summary>
    public const double TravelSecondsPerUnit = 30;
    /// <summary>One leg counts at most this many units (10 minutes): a trip that long has a quicker way the planner missed.</summary>
    private const double MaxTravelUnitsPerLeg = 600 / TravelSecondsPerUnit;
    /// <summary>A leg the travel planner finds no way for (another region nothing leads to).</summary>
    private const double UnreachableLegUnits = 3;

    /// <summary>What the calculator needs to know about an NPC or mob a quest names.</summary>
    public sealed record Target(string Name, int Level, bool Named, int HealthMultiplier, ushort RegionId, int X, int Y,
        IReadOnlyList<(string DefinitionId, int Count)> Summons, int Realm = 0);

    /// <summary>Seconds to travel between two places for a realm's player with every teleport unlocked; null when there is no way.</summary>
    public delegate double? TravelTime(Target from, Target to, int realm);

    public sealed record Result(double WorkUnits, double TravelUnits, bool Group, long Experience, long Money, IReadOnlyList<string> Lines)
    {
        /// <summary>Work plus travel, with the group multiplier applied: what experience is priced from.</summary>
        public double Units { get; init; }

        /// <summary>The part of the work that is fighting (kills and quest-spawned foes the player does).</summary>
        public double FightUnits { get; init; }

        /// <summary>The /travel planner's seconds for every journey, before the per-leg limit.</summary>
        public double TravelSeconds { get; init; }

        /// <summary>The level it was priced at (the quest's minLevel, 1-50).</summary>
        public int Level { get; init; }

        /// <summary>The cap at <see cref="Level"/> as a share of the level, after the fighting share.</summary>
        public double CapShare { get; init; }

        /// <summary>Each step in order, then the walk back to the giver when there is one.</summary>
        public IReadOnlyList<StepPrice> Steps { get; init; } = Array.Empty<StepPrice>();
    }

    /// <summary>What one step adds: its work (and the fighting part of it), and the journey to it.</summary>
    public sealed record StepPrice(string StepId, double Units, double FightUnits, double TravelUnits, double TravelSeconds,
        IReadOnlyList<string> Objectives);

    /// <summary>The experience a quest pays a player finishing it at each level of its window, minLevel..minLevel+window.</summary>
    public static IReadOnlyList<(int Level, long Experience, double ShareOfLevel)> ExperienceByLevel(QuestDirectorDefinition quest)
    {
        List<(int, long, double)> levels = new();
        int low = Math.Clamp(quest.MinLevel, 1, 50);
        int high = UsesAutoExperience(quest) ? Math.Min(50, low + AutoLevelWindow) : low;
        for (int level = low; level <= high; level++)
        {
            long experience = GetExperienceForLevel(quest, level);
            long span = DefaultLevelSpan(level);
            levels.Add((level, experience, span > 0 ? (double) experience / span : 0));
        }
        return levels;
    }

    /// <summary>Resolves an id (or a name when <c>byName</c>) to a target; null when unknown.</summary>
    public delegate Target Lookup(string idOrName, bool byName);

    public static Result Calculate(QuestDirectorDefinition quest, Lookup lookup = null, Func<int, long> mobExperience = null,
        Func<int, long> levelSpan = null, double moneyDrop = -1, TravelTime travelTime = null)
    {
        int questLevel = Math.Clamp(quest.MinLevel, 1, 50);
        lookup ??= (idOrName, byName) => WorldLookup(idOrName, byName, questLevel);
        travelTime ??= WorldTravelTime;
        mobExperience ??= DefaultMobExperience;
        levelSpan ??= DefaultLevelSpan;
        if (moneyDrop < 0) moneyDrop = DOL.GS.ServerProperties.Properties.MONEY_DROP;

        int level = Math.Clamp(quest.MinLevel, 1, 50);
        List<string> lines = new();
        List<StepPrice> steps = new();
        double work = 0, travel = 0, fight = 0, travelSeconds = 0;
        bool group = false;
        Target previous = SafeLookup(lookup, quest.StartNpcId, false);
        Target giver = previous;
        int realm = giver?.Realm ?? 0;

        // Anything the quest itself spawns and the player must fight (timed-hold waves, ambushes,
        // adds from a choice) is work too; a spawn that is also a kill target is already priced.
        HashSet<string> killTargets = new(quest.Steps.SelectMany(step => step.Objectives)
            .Where(objective => objective.Type is "kill" or "encounter" && !string.IsNullOrWhiteSpace(objective.Target))
            .Select(objective => objective.Target), StringComparer.OrdinalIgnoreCase);

        foreach (QuestDirectorStep step in quest.Steps)
        {
            List<(double Units, Target Where, string Line, bool Fight, bool Group)> objectives = step.Objectives
                .Select(objective =>
                {
                    bool objectiveGroup = false;
                    (double units, Target where, string line) = Price(objective, level, lookup, ref objectiveGroup);
                    return (units, where, line, IsFight(objective), objectiveGroup);
                })
                .OrderBy(priced => priced.Item1)
                .ToList();
            int required = Math.Clamp(step.RequiredObjectives, 0, objectives.Count);
            // "Any N of M": the player does the cheapest N, and only those can make it a group quest.
            List<(double Units, Target Where, string Line, bool Fight, bool Group)> done = required < objectives.Count ? objectives.Take(required).ToList() : objectives;
            double stepUnits = done.Sum(priced => priced.Units);
            double stepFight = done.Where(priced => priced.Fight).Sum(priced => priced.Units);
            fight += stepFight;
            group |= done.Any(priced => priced.Group);
            double spawnUnits = 0;
            foreach ((string definitionId, int count) in StepSpawns(step))
            {
                if (killTargets.Contains(definitionId)) continue;
                // Friendly or passive spawns (a freed hero, an ally holding a rite) are not fights.
                if (IsPassiveDirectorNpc(definitionId)) continue;
                spawnUnits += count * KillWeight(SafeLookup(lookup, definitionId, false), level, lookup, ref group);
            }
            if (spawnUnits > 0)
                done.Add((spawnUnits, null, $"spawned foes @{spawnUnits:0.##}", true, false));
            stepUnits += spawnUnits;
            stepFight += spawnUnits;
            fight += spawnUnits;
            work += stepUnits;

            Target where = done.Select(priced => priced.Where).FirstOrDefault(target => target != null && target.RegionId != 0);
            double secondsBefore = travelSeconds;
            double leg = Leg(previous, where, realm, travelTime, ref travelSeconds);
            travel += leg;
            if (where != null) previous = where;

            lines.Add($"{step.Id}: {stepUnits:0.##} units{(leg > 0 ? $" + {leg:0.##} travel" : "")} ({string.Join("; ", done.Select(priced => priced.Line))})");
            steps.Add(new StepPrice(step.Id, stepUnits, stepFight, leg, travelSeconds - secondsBefore, done.Select(priced => priced.Line).ToList()));
        }

        // The walk back to the giver when the last step is somewhere else.
        double homeSecondsBefore = travelSeconds;
        double home = Leg(previous, giver, realm, travelTime, ref travelSeconds);
        if (home > 0)
        {
            travel += home;
            steps.Add(new StepPrice("return-to-giver", 0, 0, home, travelSeconds - homeSecondsBefore, Array.Empty<string>()));
            lines.Add($"return to giver: {home:0.##} travel");
        }

        double units = (work + travel) * (group ? GroupMultiplier : 1);
        long span = levelSpan(level);
        long experience = PriceExperience(units, fight, level, mobExperience, levelSpan);
        long money = (long)(units * MobCoinDrop(level) * moneyDrop * MoneyPerUnit);
        lines.Add($"total {work:0.##} work ({fight:0.##} fighting, cap x{FightCapShare(fight):0.##}) + {travel:0.##} travel ({travelSeconds / 60:0.#} min){(group ? $", x{GroupMultiplier} group" : "")} = {units:0.##} units at level {level}: " +
            $"{experience.ToString("N0", CultureInfo.InvariantCulture)} xp ({(span > 0 ? 100.0 * experience / span : 0):0.#}% of the level), {money} copper");
        for (int playerLevel = level + 1; playerLevel <= Math.Min(50, level + AutoLevelWindow); playerLevel++)
        {
            long atLevel = PriceExperience(units, fight, playerLevel, mobExperience, levelSpan);
            lines.Add($"  finished at level {playerLevel}: {atLevel.ToString("N0", CultureInfo.InvariantCulture)} xp ({100.0 * atLevel / Math.Max(1, levelSpan(playerLevel)):0.#}% of the level)");
        }
        return new Result(work, travel, group, experience, money, lines)
        {
            Units = units, FightUnits = fight, TravelSeconds = travelSeconds, Level = level, Steps = steps,
            CapShare = MaxShareOfLevelAt(level) * FightCapShare(fight),
        };
    }

    /// <summary>A generated zone task's work: its kill stages in order, and the journey to each.</summary>
    public sealed record TaskPrice(double Units, double FightUnits, double TravelUnits, double TravelSeconds, bool Group);

    /// <summary>
    /// Prices a ZoneTaskGen task the way auto quests are priced: each stage's kills weighed against
    /// <paramref name="level"/>, plus the /travel time from <paramref name="giver"/> to the first stage
    /// and between stages (none back: a task finishes with a button anywhere). An area task has no
    /// giver and starts at its first stage.
    /// </summary>
    public static TaskPrice PriceTask(int level, Target giver, IReadOnlyList<(Target Target, int Kills)> stages, int realm,
        TravelTime travelTime = null)
    {
        travelTime ??= WorldTravelTime;
        level = Math.Clamp(level, 1, 50);
        double fight = 0, travel = 0, seconds = 0;
        bool group = false;
        Target previous = giver;
        foreach ((Target target, int kills) in stages)
        {
            if (target == null) continue;
            fight += Math.Max(1, kills) * KillWeight(target, level, (_, _) => null, ref group);
            if (previous != null) travel += Leg(previous, target, realm, travelTime, ref seconds);
            previous = target;
        }
        double units = (fight + travel) * (group ? GroupMultiplier : 1);
        return new TaskPrice(units, fight, travel, seconds, group);
    }

    /// <summary>
    /// A priced task's experience for a player: its units at the player's level or the task's,
    /// whichever is lower (an over-level player gets the task's price), capped like auto quests at
    /// the player's level. <paramref name="playerLevel"/> 0 prices it at the task's level.
    /// </summary>
    public static long TaskExperience(double units, double fightUnits, int taskLevel, int playerLevel) =>
        TaskExperience(units, fightUnits, taskLevel, playerLevel, DefaultMobExperience, DefaultLevelSpan);

    public static long TaskExperience(double units, double fightUnits, int taskLevel, int playerLevel,
        Func<int, long> mobExperience, Func<int, long> levelSpan)
    {
        if (units <= 0) return 0;
        taskLevel = Math.Clamp(taskLevel, 1, 50);
        int capLevel = playerLevel > 0 ? Math.Clamp(playerLevel, 1, 50) : taskLevel;
        int priceLevel = Math.Min(capLevel, taskLevel);
        long experience = (long)(units * mobExperience(priceLevel) * ExperiencePerUnit);
        long cap = (long)(levelSpan(capLevel) * MaxShareOfLevelAt(capLevel) * FightCapShare(fightUnits));
        return cap > 0 ? Math.Min(experience, cap) : experience;
    }

    /// <summary>The level auto experience is priced at for a player: their own, within minLevel..minLevel+window.</summary>
    public static int AutoPriceLevel(int minLevel, int playerLevel)
    {
        int low = Math.Clamp(minLevel, 1, 50);
        return Math.Clamp(playerLevel, low, Math.Min(50, low + AutoLevelWindow));
    }

    /// <summary>Share of the level cap a quest gets for how much of it is fighting: half with none, all at <see cref="FullCapFightUnits"/>.</summary>
    public static double FightCapShare(double fightUnits) =>
        NoFightCapShare + (1 - NoFightCapShare) * Math.Clamp(fightUnits / FullCapFightUnits, 0, 1);

    /// <summary>Units of work priced at a level: <see cref="ExperiencePerUnit"/> mob kills a unit, capped by level and fighting.</summary>
    public static long PriceExperience(double units, double fightUnits, int level, Func<int, long> mobExperience, Func<int, long> levelSpan)
    {
        if (units <= 0) return 0;
        level = Math.Clamp(level, 1, 50);
        long span = levelSpan(level);
        double perUnit = mobExperience(level) * ExperiencePerUnit;
        long experience = (long)(units * perUnit);
        long cap = (long)(span * MaxShareOfLevelAt(level) * FightCapShare(fightUnits));
        return cap > 0 ? Math.Min(experience, cap) : experience;
    }

    /// <summary>The cap on auto experience as a share of the level: 60% to level 15, sliding to 40% at 20.</summary>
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
            AutoFightUnits = rewards.AutoExperience ? result.FightUnits : 0,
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

    private static bool IsFight(QuestDirectorObjective objective) =>
        objective.Type.ToLowerInvariant() is "kill" or "encounter";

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

    /// <summary>
    /// One journey between steps, in units: the quickest /travel route (on foot, teleporters with
    /// every location unlocked, horse routes, dungeon doors) at one unit per <see cref="TravelSecondsPerUnit"/>.
    /// </summary>
    private static double Leg(Target from, Target to, int realm, TravelTime travelTime, ref double totalSeconds)
    {
        // Region 0: no fixed place (a summoned encounter), so the journey is the previous leg's.
        if (from == null || to == null || from.RegionId == 0 || to.RegionId == 0) return 0;
        double? seconds;
        try { seconds = travelTime(from, to, realm); }
        catch { seconds = null; }
        if (seconds is not double time) return UnreachableLegUnits;
        totalSeconds += time;
        return Math.Min(MaxTravelUnitsPerLeg, time / TravelSecondsPerUnit);
    }

    /// <summary>The /travel planner's time for a player of <paramref name="realm"/> with every teleport unlocked (any realm's network when unknown).</summary>
    public static double? WorldTravelTime(Target from, Target to, int realm)
    {
        WorldPoint start = new(from.RegionId, new Vector3(from.X, from.Y, 0));
        WorldPoint goal = new(to.RegionId, new Vector3(to.X, to.Y, 0));
        List<TravelLink> links = realm is >= 1 and <= 3
            ? BotTravelOptions.ForRealm((eRealm) realm)
            : new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia }.SelectMany(BotTravelOptions.ForRealm).ToList();
        List<TravelLeg> legs = BotTravelNetwork.Plan(start, goal, links);
        return legs == null ? null : BotTravelNetwork.Total(legs, start) / BotTravelNetwork.WalkSpeed;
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

    /// <summary>
    /// NPC Director definitions first, then the mob table by Mob_ID or by name. By name, of the
    /// mobs sharing it the one closest to <paramref name="questLevel"/> (two different "Tric"s).
    /// </summary>
    public static Target WorldLookup(string idOrName, bool byName) => WorldLookup(idOrName, byName, 0);

    public static Target WorldLookup(string idOrName, bool byName, int questLevel)
    {
        if (!byName && NpcDirectorRegistry.TryGetById(idOrName, out NpcDirectorDefinition director))
        {
            List<(string, int)> summons = director.Cues.SelectMany(cue => cue.Actions)
                .Concat(director.Events.SelectMany(e => e.Actions))
                .Where(action => action.Type == NpcDirectorActionType.SpawnNpcDirector && !string.IsNullOrWhiteSpace(action.Value))
                .Select(action => (action.Value, Math.Max(1, action.Number)))
                .ToList();
            return new Target(director.Name, director.Level, false, Math.Max(1, director.HealthMultiplier),
                director.Spawn?.RegionId ?? 0, director.Spawn?.X ?? 0, director.Spawn?.Y ?? 0, summons, director.Realm);
        }

        DbMob mob = byName
            ? DOLDB<DbMob>.SelectObjects(DB.Column("Name").IsEqualTo(idOrName))
                .OrderBy(candidate => questLevel > 0 ? Math.Abs(candidate.Level - questLevel) : 0)
                .FirstOrDefault()
            : GameServer.Database.FindObjectByKey<DbMob>(idOrName);
        return mob == null
            ? null
            : new Target(mob.Name, mob.Level, mob.IsNamed, 1, mob.Region, mob.X, mob.Y, Array.Empty<(string, int)>(), mob.Realm);
    }
}
