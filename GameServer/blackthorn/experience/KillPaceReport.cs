using DOL.Database;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Blackthorn.GS.Experience
{
    public sealed record KillPaceReportRow(
        int GroupSize,
        long CharacterLevelSamples,
        long Kills,
        long Sessions,
        long IntervalCount,
        long MeasuredIntervalSeconds,
        double KillsPerMinute,
        double NpcXpPerMinute,
        int P25Seconds,
        int P50Seconds,
        int P75Seconds,
        IReadOnlyDictionary<string, long> Cons);

    public static class KillPaceReport
    {
        private static readonly (string Key, int RepresentativeSeconds)[] IntervalBuckets =
        {
            ("0_10", 5),
            ("10_20", 15),
            ("20_30", 25),
            ("30_60", 45),
            ("60_120", 90),
            ("120_300", 210)
        };

        public static IReadOnlyList<KillPaceReportRow> Build(IEnumerable<DbTimeXLevel> records)
        {
            Dictionary<int, Aggregate> aggregates = new();

            foreach (DbTimeXLevel record in records ?? Enumerable.Empty<DbTimeXLevel>())
            {
                JObject root;
                try
                {
                    root = JObject.Parse(string.IsNullOrWhiteSpace(record.ExperienceSourceData) ? "{}" : record.ExperienceSourceData);
                }
                catch
                {
                    continue;
                }

                if (root["killPace"]?["byGroupSize"] is not JObject byGroupSize)
                    continue;

                foreach (JProperty property in byGroupSize.Properties())
                {
                    if (!int.TryParse(property.Name, out int groupSize) || groupSize is < 1 or > 8 || property.Value is not JObject bucket)
                        continue;

                    if (!aggregates.TryGetValue(groupSize, out Aggregate aggregate))
                    {
                        aggregate = new Aggregate();
                        aggregates[groupSize] = aggregate;
                    }

                    aggregate.Samples++;
                    aggregate.Kills += Value(bucket, "kills");
                    aggregate.Sessions += Value(bucket, "sessions");
                    aggregate.IntervalCount += Value(bucket, "intervalCount");
                    aggregate.MeasuredSeconds += Value(bucket, "measuredIntervalSeconds");
                    aggregate.NpcXp += Value(bucket, "npcXp");

                    foreach ((string key, _) in IntervalBuckets)
                        aggregate.Intervals[key] += Value(bucket["intervals"] as JObject, key);

                    if (bucket["cons"] is JObject cons)
                    {
                        foreach (JProperty con in cons.Properties())
                            aggregate.Cons[con.Name] = aggregate.Cons.GetValueOrDefault(con.Name) + (con.Value.Value<long?>() ?? 0);
                    }
                }
            }

            return aggregates.OrderBy(pair => pair.Key).Select(pair =>
            {
                Aggregate aggregate = pair.Value;
                double killsPerMinute = aggregate.MeasuredSeconds > 0
                    ? aggregate.IntervalCount * 60d / aggregate.MeasuredSeconds
                    : 0;
                double npcXpPerMinute = aggregate.MeasuredSeconds > 0
                    ? aggregate.NpcXp * 60d / aggregate.MeasuredSeconds
                    : 0;

                return new KillPaceReportRow(
                    pair.Key,
                    aggregate.Samples,
                    aggregate.Kills,
                    aggregate.Sessions,
                    aggregate.IntervalCount,
                    aggregate.MeasuredSeconds,
                    killsPerMinute,
                    npcXpPerMinute,
                    Percentile(aggregate.Intervals, aggregate.IntervalCount, 0.25),
                    Percentile(aggregate.Intervals, aggregate.IntervalCount, 0.50),
                    Percentile(aggregate.Intervals, aggregate.IntervalCount, 0.75),
                    aggregate.Cons);
            }).ToList();
        }

        public static string FormatCons(IReadOnlyDictionary<string, long> cons) => string.Join(",", cons
            .Where(pair => pair.Value > 0)
            .OrderByDescending(pair => pair.Value)
            .Select(pair => $"{pair.Key}:{pair.Value.ToString(CultureInfo.InvariantCulture)}"));

        private static long Value(JObject value, string name) => value?[name]?.Value<long?>() ?? 0;

        private static int Percentile(Dictionary<string, long> intervals, long total, double percentile)
        {
            if (total <= 0)
                return 0;

            long target = Math.Max(1, (long)Math.Ceiling(total * percentile));
            long cumulative = 0;
            foreach ((string key, int representativeSeconds) in IntervalBuckets)
            {
                cumulative += intervals.GetValueOrDefault(key);
                if (cumulative >= target)
                    return representativeSeconds;
            }

            return IntervalBuckets[^1].RepresentativeSeconds;
        }

        private sealed class Aggregate
        {
            public long Samples;
            public long Kills;
            public long Sessions;
            public long IntervalCount;
            public long MeasuredSeconds;
            public long NpcXp;
            public Dictionary<string, long> Intervals { get; } = IntervalBuckets.ToDictionary(bucket => bucket.Key, _ => 0L, StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, long> Cons { get; } = new(StringComparer.OrdinalIgnoreCase);
        }
    }
}
