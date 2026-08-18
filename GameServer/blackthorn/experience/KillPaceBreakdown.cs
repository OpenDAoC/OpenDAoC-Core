using Newtonsoft.Json;
using System;
using System.Collections.Generic;

namespace Blackthorn.GS.Experience
{
    public sealed class KillPaceBreakdown
    {
        public const int CurrentVersion = 1;
        public const int SessionTimeoutSeconds = 5 * 60;

        [JsonProperty("version")]
        public int Version { get; set; } = CurrentVersion;

        [JsonProperty("byGroupSize")]
        public Dictionary<string, KillPaceGroupBucket> ByGroupSize { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("excluded")]
        public Dictionary<string, long> Excluded { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("groupSizeChanges")]
        public long GroupSizeChanges { get; set; }

        [JsonProperty("lastObservedGroupSize", NullValueHandling = NullValueHandling.Ignore)]
        public int? LastObservedGroupSize { get; set; }

        public void RecordExcluded(string reason)
        {
            reason = string.IsNullOrWhiteSpace(reason) ? "other" : reason;
            Excluded.TryGetValue(reason, out long count);
            Excluded[reason] = count + 1;
        }

        public void RecordKill(int effectiveGroupSize, string mobCon, long npcXp, DateTime recordedAtUtc, string groupSignature = null, ushort? zoneId = null)
        {
            effectiveGroupSize = Math.Clamp(effectiveGroupSize, 1, 8);
            string key = effectiveGroupSize.ToString();

            if (!ByGroupSize.TryGetValue(key, out KillPaceGroupBucket bucket))
            {
                bucket = new KillPaceGroupBucket();
                ByGroupSize[key] = bucket;
            }

            bool groupSizeChanged = LastObservedGroupSize.HasValue && LastObservedGroupSize.Value != effectiveGroupSize;
            if (groupSizeChanged)
                GroupSizeChanges++;

            bucket.RecordKill(mobCon, npcXp, recordedAtUtc, groupSignature, zoneId, groupSizeChanged);
            LastObservedGroupSize = effectiveGroupSize;
        }

        public void Normalize()
        {
            ByGroupSize ??= new(StringComparer.OrdinalIgnoreCase);
            Excluded ??= new(StringComparer.OrdinalIgnoreCase);

            foreach (KillPaceGroupBucket bucket in ByGroupSize.Values)
                bucket?.Normalize();
        }
    }

    public sealed class KillPaceGroupBucket
    {
        [JsonProperty("kills")]
        public long Kills { get; set; }

        [JsonProperty("measuredIntervalSeconds")]
        public long MeasuredIntervalSeconds { get; set; }

        [JsonProperty("sessions")]
        public long Sessions { get; set; }

        [JsonProperty("npcXp")]
        public long NpcXp { get; set; }

        [JsonProperty("intervalCount")]
        public long IntervalCount { get; set; }

        [JsonProperty("maxIntervalSeconds")]
        public long MaxIntervalSeconds { get; set; }

        [JsonProperty("intervals")]
        public Dictionary<string, long> Intervals { get; set; } = NewIntervalDictionary();

        [JsonProperty("cons")]
        public Dictionary<string, long> Cons { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        // Persisting the last sample lets a reconnect continue a recent session. It is omitted from reports.
        [JsonProperty("lastKillUtc", NullValueHandling = NullValueHandling.Ignore)]
        public DateTime? LastKillUtc { get; set; }

        [JsonProperty("lastGroupSignature", NullValueHandling = NullValueHandling.Ignore)]
        public string LastGroupSignature { get; set; }

        [JsonProperty("lastZoneId", NullValueHandling = NullValueHandling.Ignore)]
        public ushort? LastZoneId { get; set; }

        public void RecordKill(string mobCon, long npcXp, DateTime recordedAtUtc, string groupSignature, ushort? zoneId, bool forceNewSession)
        {
            recordedAtUtc = recordedAtUtc.Kind == DateTimeKind.Utc ? recordedAtUtc : recordedAtUtc.ToUniversalTime();
            Kills++;
            NpcXp += Math.Max(0, npcXp);

            mobCon = string.IsNullOrWhiteSpace(mobCon) ? "unknown" : mobCon;
            Cons.TryGetValue(mobCon, out long conCount);
            Cons[mobCon] = conCount + 1;

            double elapsed = LastKillUtc.HasValue ? (recordedAtUtc - LastKillUtc.Value).TotalSeconds : -1;
            bool contextChanged = LastKillUtc.HasValue &&
                ((!string.Equals(LastGroupSignature, groupSignature, StringComparison.Ordinal)) || LastZoneId != zoneId);

            if (elapsed < 0 || elapsed > KillPaceBreakdown.SessionTimeoutSeconds || contextChanged || forceNewSession)
            {
                Sessions++;
            }
            else
            {
                long seconds = Math.Max(0, (long)Math.Round(elapsed, MidpointRounding.AwayFromZero));
                MeasuredIntervalSeconds += seconds;
                IntervalCount++;
                MaxIntervalSeconds = Math.Max(MaxIntervalSeconds, seconds);
                string intervalKey = GetIntervalKey(seconds);
                Intervals.TryGetValue(intervalKey, out long intervalCount);
                Intervals[intervalKey] = intervalCount + 1;
            }

            LastKillUtc = recordedAtUtc;
            LastGroupSignature = groupSignature;
            LastZoneId = zoneId;
        }

        public void Normalize()
        {
            Intervals ??= NewIntervalDictionary();
            Cons ??= new(StringComparer.OrdinalIgnoreCase);
        }

        public static string GetIntervalKey(long seconds) => seconds switch
        {
            <= 10 => "0_10",
            <= 20 => "10_20",
            <= 30 => "20_30",
            <= 60 => "30_60",
            <= 120 => "60_120",
            _ => "120_300"
        };

        private static Dictionary<string, long> NewIntervalDictionary() => new(StringComparer.OrdinalIgnoreCase)
        {
            ["0_10"] = 0,
            ["10_20"] = 0,
            ["20_30"] = 0,
            ["30_60"] = 0,
            ["60_120"] = 0,
            ["120_300"] = 0
        };
    }
}
