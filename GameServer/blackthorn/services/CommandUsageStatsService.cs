using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using DOL.GS.ServerProperties;

namespace DOL.GS.Services
{
    public static class CommandUsageStatsService
    {
        private const string CounterPrefix = "cmd_";
        private const string LeaderboardKey = "cmd_usage_counts";
        private const int RedisRetryDelaySeconds = 30;

        private static readonly ConcurrentDictionary<string, long> _localCounts = new(StringComparer.OrdinalIgnoreCase);
        private static DateTime _redisRetryAfterUtc = DateTime.MinValue;

        public sealed class CommandUsageCount
        {
            public CommandUsageCount(string commandName, long count)
            {
                CommandName = commandName;
                Count = count;
            }

            public string CommandName { get; }
            public long Count { get; }
        }

        public static void IncrementCommand(string commandName)
        {
            string counterKey = GetCounterKey(commandName);
            if (string.IsNullOrEmpty(counterKey))
                return;

            if (TryIncrementRedis(counterKey))
                return;

            _localCounts.AddOrUpdate(counterKey, 1, (_, existing) => existing + 1);
        }

        public static IReadOnlyList<CommandUsageCount> GetTopCommands(int count)
        {
            if (count <= 0)
                return Array.Empty<CommandUsageCount>();

            if (TryGetRedisTopCommands(count, out List<CommandUsageCount> redisCounts))
                return redisCounts;

            List<CommandUsageCount> localCounts = new List<CommandUsageCount>();
            foreach (KeyValuePair<string, long> pair in _localCounts)
            {
                if (pair.Value <= 0)
                    continue;

                string commandName = GetDisplayCommandName(pair.Key);
                if (string.IsNullOrEmpty(commandName))
                    continue;

                localCounts.Add(new CommandUsageCount(commandName, pair.Value));
            }

            localCounts.Sort(CompareCommandUsageCounts);
            if (localCounts.Count > count)
                localCounts.RemoveRange(count, localCounts.Count - count);

            return localCounts;
        }

        private static bool TryIncrementRedis(string counterKey)
        {
            if (!ShouldTryRedis())
                return false;

            if (RedisManager.TryIncrementCounterWithLeaderboard(counterKey, LeaderboardKey, out _))
            {
                _redisRetryAfterUtc = DateTime.MinValue;
                return true;
            }

            MarkRedisUnavailable();
            return false;
        }

        private static bool TryGetRedisTopCommands(int count, out List<CommandUsageCount> commands)
        {
            commands = new List<CommandUsageCount>();

            if (!ShouldTryRedis())
                return false;

            if (!RedisManager.TryGetSortedSetByRankWithScores(LeaderboardKey, count, out List<KeyValuePair<string, long>> redisCounts))
            {
                MarkRedisUnavailable();
                return false;
            }

            foreach (KeyValuePair<string, long> pair in redisCounts)
            {
                if (pair.Value <= 0)
                    continue;

                string commandName = GetDisplayCommandName(pair.Key);
                if (string.IsNullOrEmpty(commandName))
                    continue;

                commands.Add(new CommandUsageCount(commandName, pair.Value));
            }

            _redisRetryAfterUtc = DateTime.MinValue;
            return true;
        }

        private static int CompareCommandUsageCounts(CommandUsageCount left, CommandUsageCount right)
        {
            int countComparison = right.Count.CompareTo(left.Count);
            if (countComparison != 0)
                return countComparison;

            return StringComparer.OrdinalIgnoreCase.Compare(left.CommandName, right.CommandName);
        }

        private static bool ShouldTryRedis()
        {
            return !string.IsNullOrWhiteSpace(Properties.REDIS_URL) &&
                DateTime.UtcNow >= _redisRetryAfterUtc;
        }

        private static void MarkRedisUnavailable()
        {
            _redisRetryAfterUtc = DateTime.UtcNow.AddSeconds(RedisRetryDelaySeconds);
        }

        private static string GetCounterKey(string commandName)
        {
            string normalizedCommand = NormalizeCommandName(commandName);
            return string.IsNullOrEmpty(normalizedCommand) ? string.Empty : CounterPrefix + normalizedCommand;
        }

        private static string GetDisplayCommandName(string counterKey)
        {
            return NormalizeCommandName(counterKey);
        }

        private static string NormalizeCommandName(string commandName)
        {
            if (string.IsNullOrWhiteSpace(commandName))
                return string.Empty;

            string normalized = commandName.Trim();
            if (normalized.StartsWith(CounterPrefix, StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring(CounterPrefix.Length);

            if (normalized.Length > 0 && (normalized[0] == '/' || normalized[0] == '&'))
                normalized = normalized.Substring(1);

            int separatorIndex = normalized.IndexOfAny(new[] { ' ', '\t', '\r', '\n' });
            if (separatorIndex >= 0)
                normalized = normalized.Substring(0, separatorIndex);

            return normalized.Trim().ToLowerInvariant();
        }
    }
}
