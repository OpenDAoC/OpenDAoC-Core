using DOL.Database;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Blackthorn.GS
{
    /// <summary>
    /// Static manager class for Blackthorn mob creature type rule matching
    /// </summary>
    public static class MobCreatureTypeRuleManager
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static CreatureTypeRuleCache _creatureTypeRules = CreatureTypeRuleCache.Empty;
        private static int _creatureTypeRuleCacheVersion;
        public static int CreatureTypeRuleCacheVersion => _creatureTypeRuleCacheVersion;

        public static void InitializeCreatureTypeRuleCache(IList<DbMobCreatureTypeRule> rules)
        {
            _creatureTypeRules = CreatureTypeRuleCache.Build(rules, GetWorldNpcsForCreatureTypeRarity());
            _creatureTypeRuleCacheVersion++;

            if (log.IsInfoEnabled)
                log.Info($"Loaded {_creatureTypeRules.RuleCount} mob creature type rules.");
        }

        public static void InitializeCreatureTypeRuleCache(
            IList<DbMobCreatureTypeRule> rules,
            IEnumerable<GameNPC> worldNpcsForRarity)
        {
            _creatureTypeRules = CreatureTypeRuleCache.Build(rules, worldNpcsForRarity);
            _creatureTypeRuleCacheVersion++;

            if (log.IsInfoEnabled)
                log.Info($"Loaded {_creatureTypeRules.RuleCount} mob creature type rules.");
        }

        private static IEnumerable<GameNPC> GetWorldNpcsForCreatureTypeRarity()
        {
            try
            {
                return WorldMgr.GetAllNPCs();
            }
            catch (Exception ex)
            {
                log.Warn("Unable to count world NPC creature type rarity; falling back to rule order.", ex);
                return Array.Empty<GameNPC>();
            }
        }

        public static List<string> GetCreatureTypeNames(GameNPC mob)
        {
            if (mob == null)
                return new List<string>();

            List<string> customTypes = _creatureTypeRules.GetMatches(mob);
            if (customTypes.Count > 0)
                return customTypes;

            string bodyType = ((NpcTemplateMgr.eBodyType)mob.BodyType).ToString().ToLower();
            return mob.BodyType > 0
                ? new List<string> { bodyType }
                : new List<string>();
        }

        private sealed class CreatureTypeRuleCache
        {
            public static readonly CreatureTypeRuleCache Empty = new CreatureTypeRuleCache(
                Array.Empty<CreatureTypeRule>(),
                Array.Empty<CreatureTypeRule>(),
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

            private readonly CreatureTypeRule[] _rules;
            private readonly CreatureTypeRule[] _fallbackRules;
            private readonly Dictionary<string, int> _creatureTypeWorldCounts;

            public int RuleCount { get; }

            private CreatureTypeRuleCache(
                CreatureTypeRule[] rules,
                CreatureTypeRule[] fallbackRules,
                Dictionary<string, int> creatureTypeWorldCounts)
            {
                _rules = rules;
                _fallbackRules = fallbackRules;
                _creatureTypeWorldCounts = creatureTypeWorldCounts;
                RuleCount = rules.Length + fallbackRules.Length;
            }

            public static CreatureTypeRuleCache Build(IList<DbMobCreatureTypeRule> rules, IEnumerable<GameNPC> worldNpcsForRarity)
            {
                if (rules == null || rules.Count == 0)
                    return Empty;

                var validRules = rules
                    .Where(rule => rule.Enabled)
                    .Where(rule => !string.IsNullOrWhiteSpace(rule.CreatureType))
                    .Where(rule => !string.IsNullOrWhiteSpace(rule.MatchField))
                    .Where(rule => !string.IsNullOrWhiteSpace(rule.MatchOperator))
                    .Where(rule => !string.IsNullOrWhiteSpace(rule.MatchValue))
                    .OrderBy(rule => rule.Priority)
                    .ThenBy(rule => rule.CreatureType)
                    .ToList();

                var parsedRules = new List<CreatureTypeRule>();

                foreach (DbMobCreatureTypeRule rule in validRules)
                {
                    string field = rule.MatchField.Trim();
                    string op = rule.MatchOperator.Trim();
                    string value = rule.MatchValue.Trim();
                    string creatureType = rule.CreatureType.Trim().ToLowerInvariant();

                    if (field.Equals("Name", StringComparison.OrdinalIgnoreCase) &&
                        op.Equals("Contains", StringComparison.OrdinalIgnoreCase))
                    {
                        parsedRules.Add(new CreatureTypeRule(rule.Priority, creatureType, field, op, value.ToLowerInvariant()));
                        continue;
                    }

                    if (field.Equals("Name", StringComparison.OrdinalIgnoreCase) &&
                        op.Equals("StartsWith", StringComparison.OrdinalIgnoreCase))
                    {
                        parsedRules.Add(new CreatureTypeRule(rule.Priority, creatureType, field, op, value.ToLowerInvariant()));
                        continue;
                    }

                    if (field.Equals("Model", StringComparison.OrdinalIgnoreCase) &&
                        op.Equals("Equals", StringComparison.OrdinalIgnoreCase) &&
                        ushort.TryParse(value, out ushort model))
                    {
                        parsedRules.Add(new CreatureTypeRule(rule.Priority, creatureType, field, op, model));
                        continue;
                    }

                    if (field.Equals("Flags", StringComparison.OrdinalIgnoreCase) &&
                        op.Equals("HasFlag", StringComparison.OrdinalIgnoreCase) &&
                        TryParseNpcFlag(value, out uint flag))
                    {
                        parsedRules.Add(new CreatureTypeRule(rule.Priority, creatureType, field, op, flag));
                        continue;
                    }

                    if (field.Equals("BodyType", StringComparison.OrdinalIgnoreCase) &&
                        op.Equals("Equals", StringComparison.OrdinalIgnoreCase) &&
                        TryParseBodyType(value, out ushort bodyType))
                    {
                        parsedRules.Add(new CreatureTypeRule(
                            rule.Priority,
                            creatureType,
                            field,
                            op,
                            bodyType,
                            isFallback: rule.Priority >= 100));
                    }
                }

                CreatureTypeRule[] orderedRules = parsedRules
                    .Where(rule => !rule.IsFallback)
                    .OrderBy(rule => rule.Priority)
                    .ThenBy(rule => rule.CreatureType)
                    .ToArray();

                CreatureTypeRule[] fallbackRules = parsedRules
                    .Where(rule => rule.IsFallback)
                    .OrderBy(rule => rule.Priority)
                    .ThenBy(rule => rule.CreatureType)
                    .ToArray();

                return new CreatureTypeRuleCache(
                    orderedRules,
                    fallbackRules,
                    CountCreatureTypesInWorld(orderedRules, worldNpcsForRarity));
            }

            public List<string> GetMatches(GameNPC mob)
            {
                var matches = new List<CreatureTypeMatch>();

                foreach (CreatureTypeRule rule in _rules)
                {
                    if (!rule.IsMatch(mob)) continue;
                    if (matches.Any(match => string.Equals(match.CreatureType, rule.CreatureType, StringComparison.OrdinalIgnoreCase))) continue;

                    matches.Add(new CreatureTypeMatch(
                        rule.CreatureType,
                        GetCreatureTypeWorldCount(rule.CreatureType),
                        rule.Priority));
                }

                if (matches.Count == 0)
                    return GetFallbackMatches(mob);

                CreatureTypeMatch rarest = matches
                    .OrderBy(match => match.WorldCount)
                    .ThenBy(match => match.Priority)
                    .ThenBy(match => match.CreatureType)
                    .First();

                return new List<string> { rarest.CreatureType };
            }

            private List<string> GetFallbackMatches(GameNPC mob)
            {
                foreach (CreatureTypeRule rule in _fallbackRules)
                {
                    if (rule.IsMatch(mob))
                        return new List<string> { rule.CreatureType };
                }

                return new List<string>();
            }

            private int GetCreatureTypeWorldCount(string creatureType)
            {
                return _creatureTypeWorldCounts.TryGetValue(creatureType, out int count)
                    ? count
                    : int.MaxValue;
            }

            private static Dictionary<string, int> CountCreatureTypesInWorld(
                CreatureTypeRule[] rules,
                IEnumerable<GameNPC> worldNpcsForRarity)
            {
                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                if (worldNpcsForRarity == null)
                    return counts;

                // Rules inspect only these fields. Reuse matches for duplicate spawns while
                // still counting every NPC; keep this snapshot local to startup/rebuild.
                var matchesByNpc = new Dictionary<
                    (string Name, ushort Model, GameNPC.eFlags Flags, ushort BodyType), HashSet<string>>();
                foreach (GameNPC npc in worldNpcsForRarity)
                {
                    if (npc == null) continue;

                    var key = (npc.Name ?? string.Empty, npc.Model, npc.Flags, npc.BodyType);
                    if (!matchesByNpc.TryGetValue(key, out HashSet<string> matchedTypes))
                    {
                        matchedTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        string normalizedName = key.Item1.ToLowerInvariant();
                        foreach (CreatureTypeRule rule in rules)
                        {
                            if (rule.IsMatch(npc, normalizedName))
                                matchedTypes.Add(rule.CreatureType);
                        }
                        matchesByNpc.Add(key, matchedTypes);
                    }

                    foreach (string creatureType in matchedTypes)
                    {
                        counts.TryGetValue(creatureType, out int count);
                        counts[creatureType] = count + 1;
                    }
                }

                return counts;
            }

            private static bool TryParseNpcFlag(string value, out uint flag)
            {
                if (uint.TryParse(value, out flag))
                    return true;

                if (Enum.TryParse(value, true, out GameNPC.eFlags parsedFlag))
                {
                    flag = (uint)parsedFlag;
                    return true;
                }

                flag = 0;
                return false;
            }

            private static bool TryParseBodyType(string value, out ushort bodyType)
            {
                if (ushort.TryParse(value, out bodyType))
                    return true;

                if (Enum.TryParse(value, true, out NpcTemplateMgr.eBodyType parsedBodyType))
                {
                    bodyType = (ushort)parsedBodyType;
                    return true;
                }

                bodyType = 0;
                return false;
            }
        }

        private readonly struct CreatureTypeRule
        {
            private readonly object _matchValue;
            private readonly string _field;
            private readonly string _operator;

            public CreatureTypeRule(
                int priority,
                string creatureType,
                string field,
                string op,
                object matchValue,
                bool isFallback = false)
            {
                Priority = priority;
                CreatureType = creatureType;
                _field = field;
                _operator = op;
                _matchValue = matchValue;
                IsFallback = isFallback;
            }

            public int Priority { get; }
            public string CreatureType { get; }
            public bool IsFallback { get; }

            public bool IsMatch(GameNPC mob, string normalizedName = null)
            {
                if (_field.Equals("Name", StringComparison.OrdinalIgnoreCase) &&
                    _operator.Equals("Contains", StringComparison.OrdinalIgnoreCase))
                {
                    string name = normalizedName ?? mob.Name?.ToLowerInvariant() ?? string.Empty;
                    return name.Contains((string)_matchValue);
                }

                if (_field.Equals("Name", StringComparison.OrdinalIgnoreCase) &&
                    _operator.Equals("StartsWith", StringComparison.OrdinalIgnoreCase))
                {
                    string name = normalizedName ?? mob.Name?.ToLowerInvariant() ?? string.Empty;
                    return name.StartsWith((string)_matchValue);
                }

                if (_field.Equals("Model", StringComparison.OrdinalIgnoreCase) &&
                    _operator.Equals("Equals", StringComparison.OrdinalIgnoreCase))
                {
                    return mob.Model == (ushort)_matchValue;
                }

                if (_field.Equals("Flags", StringComparison.OrdinalIgnoreCase) &&
                    _operator.Equals("HasFlag", StringComparison.OrdinalIgnoreCase))
                {
                    uint flag = (uint)_matchValue;
                    return (((uint)mob.Flags) & flag) == flag;
                }

                if (_field.Equals("BodyType", StringComparison.OrdinalIgnoreCase) &&
                    _operator.Equals("Equals", StringComparison.OrdinalIgnoreCase))
                {
                    return mob.BodyType == (ushort)_matchValue;
                }

                return false;
            }
        }

        private readonly record struct CreatureTypeMatch(
            string CreatureType,
            int WorldCount,
            int Priority);

    }
}
