using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Events;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS.Services
{
    public static class CommandUsageStatsService
    {
        private const string CounterPrefix = "cmd_";
        private const string LeaderboardKey = "cmd_usage_counts";
        private const int RedisRetryDelaySeconds = 30;
        private const int FlushIntervalMs = 60000;

        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly ConcurrentDictionary<string, long> _localCounts = new(StringComparer.OrdinalIgnoreCase);
        private static DateTime _redisRetryAfterUtc = DateTime.MinValue;

        private static Timer _flushTimer;
        private static int _isFlushing;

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

        public static bool Init()
        {
            if (_flushTimer != null)
                return true;

            _flushTimer = new Timer(FlushPendingCounts, null, FlushIntervalMs, FlushIntervalMs);
            log.Info("CommandUsageStatsService initialized");
            return true;
        }

        public static void Shutdown()
        {
            Timer timer = Interlocked.Exchange(ref _flushTimer, null);
            timer?.Change(Timeout.Infinite, Timeout.Infinite);
            timer?.Dispose();

            FlushPendingCounts();
        }

        public static void IncrementCommand(string commandName)
        {
            string counterKey = GetCounterKey(commandName);
            if (string.IsNullOrEmpty(counterKey))
                return;

            _localCounts.AddOrUpdate(counterKey, 1, (_, existing) => existing + 1);
        }

        public static IReadOnlyList<CommandUsageCount> GetTopCommands(int count)
        {
            if (count <= 0)
                return Array.Empty<CommandUsageCount>();

            List<CommandUsageCount> results = TryGetRedisTopCommands(count, out List<CommandUsageCount> redisCounts)
                ? MergeLocalCounts(redisCounts)
                : MergeLocalCounts(null);

            results.Sort(CompareCommandUsageCounts);
            if (results.Count > count)
                results.RemoveRange(count, results.Count - count);

            return results;
        }

        private static void FlushPendingCounts(object _ = null)
        {
            if (_localCounts.IsEmpty || Interlocked.Exchange(ref _isFlushing, 1) == 1)
                return;

            List<KeyValuePair<string, long>> deltas = new();

            try
            {
                if (!ShouldTryRedis())
                    return;

                foreach (string counterKey in _localCounts.Keys)
                {
                    if (_localCounts.TryRemove(counterKey, out long delta) && delta > 0)
                        deltas.Add(new KeyValuePair<string, long>(counterKey, delta));
                }

                if (deltas.Count == 0)
                    return;

                if (RedisManager.TryIncrementCountersWithLeaderboard(deltas, LeaderboardKey))
                {
                    _redisRetryAfterUtc = DateTime.MinValue;
                }
                else
                {
                    MarkRedisUnavailable();
                    Requeue(deltas);
                }
            }
            catch (Exception ex)
            {
                log.Error($"Failed to flush {deltas.Count} command usage counters to Redis.", ex);
                MarkRedisUnavailable();
                Requeue(deltas);
            }
            finally
            {
                Interlocked.Exchange(ref _isFlushing, 0);
            }
        }

        private static void Requeue(IEnumerable<KeyValuePair<string, long>> deltas)
        {
            foreach (KeyValuePair<string, long> delta in deltas)
                _localCounts.AddOrUpdate(delta.Key, delta.Value, (_, existing) => existing + delta.Value);
        }

        private static List<CommandUsageCount> MergeLocalCounts(List<CommandUsageCount> redisCounts)
        {
            Dictionary<string, long> merged = new(StringComparer.OrdinalIgnoreCase);

            if (redisCounts != null)
            {
                foreach (CommandUsageCount entry in redisCounts)
                    merged[entry.CommandName] = entry.Count;
            }

            foreach (KeyValuePair<string, long> pair in _localCounts)
            {
                if (pair.Value <= 0)
                    continue;

                string commandName = GetDisplayCommandName(pair.Key);
                if (string.IsNullOrEmpty(commandName))
                    continue;

                merged.TryGetValue(commandName, out long existing);
                merged[commandName] = existing + pair.Value;
            }

            List<CommandUsageCount> results = new(merged.Count);
            foreach (KeyValuePair<string, long> pair in merged)
            {
                if (pair.Value <= 0)
                    continue;

                results.Add(new CommandUsageCount(pair.Key, pair.Value));
            }

            return results;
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

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            Shutdown();
        }
    }
}
