using System;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS.AntiCheat
{
    /// <summary>
    /// Bounded, asynchronous persistence adapter for compact timing summaries
    /// and selected raw evidence. Packet handlers only enqueue observations.
    /// </summary>
    public static class ActionTimingPersistenceService
    {
        public const int ModelVersion = 2;
        private const int FlushIntervalMs = 5_000;
        private const int MaxBatchSize = 5_000;
        private const int RawRetentionDays = 7;
        private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly ActionTimingQueue<PendingObservation> Pending = new();
        private static readonly ActionTimingQueue<DbActionTimingActionBucket> PendingActionBuckets = new();
        private static readonly ActionTimingQueue<DbActionTimingPairBucket> PendingPairBuckets = new();
        private static readonly ActionTimingQueue<DbActionTimingChainBucket> PendingChainBuckets = new();
        private static readonly ActionTimingQueue<DbActionTimingCapture> PendingCaptures = new();
        private static readonly ActionTimingQueue<DbActionTimingCaptureEvent> PendingCaptureEvents = new();
        private static Timer _flushTimer;
        private static ActionTimingCaptureBudget _captureBudget;
        private static int _isFlushing;
        private static int _flushCount;
        private static long _reportedDrops;

        public static bool Init()
        {
            if (!Properties.ACTION_TIMING_DETECTION_ENABLED)
            {
                Log.Info("ActionTimingPersistenceService disabled by server property");
                return true;
            }

            if (_flushTimer != null)
                return true;

            // Cold startup read only; packet handlers never query the database for budgets.
            try
            {
                DateTime day = DateTime.UtcNow.Date;
                var existing = GameServer.Database.SelectObjects<DbActionTimingCapture>(
                    DB.Column("StartedAt").IsGreaterOrEqualTo(day));
                if (existing == null) throw new InvalidOperationException("Capture budget history unavailable");
                var reservations = new List<KeyValuePair<string, string>>();
                foreach (var capture in existing)
                    reservations.Add(new KeyValuePair<string, string>(capture.AccountName,
                        capture.Reason.StartsWith("pattern:", StringComparison.Ordinal) || capture.Reason == "baseline"
                            ? capture.Reason : "historical:" + capture.ID));
                _captureBudget = new ActionTimingCaptureBudget(day, reservations);
            }
            catch (Exception ex)
            {
                Log.Error("Raw timing captures disabled: could not restore daily account budgets. Summaries remain enabled.", ex);
            }
            _flushTimer = new Timer(Flush, null, FlushIntervalMs, FlushIntervalMs);
            Log.Info("ActionTimingPersistenceService initialized in shadow mode");
            return true;
        }

        public static void Record(GameClient client, DateTime observedAtUtc, ActionTimingFeature feature)
        {
            if (!Properties.ACTION_TIMING_DETECTION_ENABLED)
                return;

            GamePlayer player = client?.Player;
            if (player == null)
                return;

            Pending.Enqueue(new PendingObservation(
                FloorToFiveMinutes(observedAtUtc),
                client.Account?.Name ?? string.Empty,
                player.DBCharacter?.ObjectId ?? player.InternalID ?? string.Empty,
                player.Name ?? string.Empty,
                feature));
        }

        public static string BeginCapture(
            GameClient client,
            string sessionId,
            DateTime startedAtUtc,
            string reason,
            bool populationSample)
        {
            if (!Properties.ACTION_TIMING_DETECTION_ENABLED)
                return null;

            GamePlayer player = client?.Player;
            if (player == null)
                return null;

            // Reserve conservatively before enqueueing; failed writes never replenish the budget.
            if (_captureBudget == null || !_captureBudget.TryReserve(client.Account?.Name, reason, startedAtUtc))
                return null;

            string captureId = Guid.NewGuid().ToString("N");
            bool queued = PendingCaptures.Enqueue(new DbActionTimingCapture
            {
                ID = captureId,
                AccountName = client.Account?.Name ?? string.Empty,
                CharacterID = player.DBCharacter?.ObjectId ?? player.InternalID ?? string.Empty,
                CharacterName = player.Name ?? string.Empty,
                SessionID = sessionId ?? string.Empty,
                StartedAt = startedAtUtc,
                ExpiresAt = startedAtUtc.AddDays(RawRetentionDays),
                Reason = reason ?? string.Empty,
                PopulationSample = populationSample,
                ModelVersion = ModelVersion
            });
            return queued ? captureId : null;
        }

        public static void RecordCaptureEvent(
            string captureId,
            int ordinal,
            DateTime observedAtUtc,
            ActionTimingFeature feature)
        {
            if (!Properties.ACTION_TIMING_DETECTION_ENABLED
                || string.IsNullOrWhiteSpace(captureId))
                return;

            ActionTimingPair? pair = feature.Pair;
            PendingCaptureEvents.Enqueue(new DbActionTimingCaptureEvent
            {
                CaptureID = captureId,
                Ordinal = ordinal,
                ObservedAt = observedAtUtc,
                ServerTimestampMs = feature.Sample.ServerTimestampMs,
                ClientTimestampMs = feature.Sample.ClientTimestampMs.HasValue ? feature.Sample.ClientTimestampMs.Value : DbActionTimingCaptureEvent.NoClientTimestamp,
                PacketSequence = feature.Sample.PacketSequence,
                ActionKey = feature.Sample.Action.ToString(),
                ActionName = feature.Sample.Action.Name ?? string.Empty,
                PacketKey = feature.Sample.Action.PacketKey,
                Outcome = feature.Sample.Outcome.ToString(),
                GapMs = pair.HasValue ? pair.Value.GapMs : DbActionTimingCaptureEvent.NoGap,
                UsedClientClock = pair?.UsedClientClock ?? feature.Sample.ClientTimestampMs.HasValue,
                SequenceContinuous = pair?.SequenceContinuous ?? false
            });
        }

        public static void Shutdown()
        {
            ActionTimingMonitor.FinishAll();
            Timer timer = Interlocked.Exchange(ref _flushTimer, null);
            timer?.Change(Timeout.Infinite, Timeout.Infinite);
            timer?.Dispose();

            for (int attempt = 0; attempt < 10 && HasPending(); attempt++)
                Flush();

            if (HasPending())
                Log.Warn("Action-timing persistence still has queued records after bounded shutdown flush.");
        }

        private static void Flush(object _ = null)
        {
            if (Interlocked.Exchange(ref _isFlushing, 1) != 0)
                return;

            var drained = new List<PendingObservation>(MaxBatchSize);
            var actionBuckets = new List<DbActionTimingActionBucket>();
            var pairBuckets = new List<DbActionTimingPairBucket>();
            var chainBuckets = new List<DbActionTimingChainBucket>();
            var captures = new List<DbActionTimingCapture>();
            var captureEvents = new List<DbActionTimingCaptureEvent>();
            try
            {
                long drops = Pending.Dropped + PendingActionBuckets.Dropped + PendingPairBuckets.Dropped
                    + PendingChainBuckets.Dropped + PendingCaptures.Dropped + PendingCaptureEvents.Dropped;
                if (drops != _reportedDrops)
                {
                    Log.Warn($"Action-timing queue capacity reached: {drops - _reportedDrops} records dropped since last flush; {drops} total. Evidence during this outage is incomplete.");
                    _reportedDrops = drops;
                }
                while (drained.Count < MaxBatchSize && Pending.TryDequeue(out PendingObservation observation))
                    drained.Add(observation);
                while (actionBuckets.Count < MaxBatchSize && PendingActionBuckets.TryDequeue(out DbActionTimingActionBucket actionBucket))
                    actionBuckets.Add(actionBucket);
                while (pairBuckets.Count < MaxBatchSize && PendingPairBuckets.TryDequeue(out DbActionTimingPairBucket pairBucket))
                    pairBuckets.Add(pairBucket);
                while (chainBuckets.Count < MaxBatchSize && PendingChainBuckets.TryDequeue(out DbActionTimingChainBucket chainBucket))
                    chainBuckets.Add(chainBucket);
                while (captures.Count < MaxBatchSize && PendingCaptures.TryDequeue(out DbActionTimingCapture capture))
                    captures.Add(capture);
                while (captureEvents.Count < MaxBatchSize && PendingCaptureEvents.TryDequeue(out DbActionTimingCaptureEvent captureEvent))
                    captureEvents.Add(captureEvent);

                BuildBuckets(
                    drained,
                    out List<DbActionTimingActionBucket> actions,
                    out List<DbActionTimingPairBucket> pairs,
                    out List<DbActionTimingChainBucket> chains);
                actionBuckets.AddRange(actions);
                pairBuckets.AddRange(pairs);
                chainBuckets.AddRange(chains);
                AddBatch(actionBuckets, PendingActionBuckets, "action buckets");
                AddBatch(pairBuckets, PendingPairBuckets, "pair buckets");
                AddBatch(chainBuckets, PendingChainBuckets, "chain buckets");
                AddBatch(captures, PendingCaptures, "captures");
                AddBatch(captureEvents, PendingCaptureEvents, "capture events");

                if (Interlocked.Increment(ref _flushCount) % 12 == 0)
                    DeleteExpiredRawEvidence();
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to persist action-timing batch ({drained.Count} observations).", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _isFlushing, 0);
            }
        }

        internal static void RecordCompletedChain(string account, string characterId, string characterName,
            DateTime observedAtUtc, ActionTimingSample last, ActionTimingChain chain)
        {
            if (chain == null || !Properties.ACTION_TIMING_DETECTION_ENABLED) return;
            Pending.Enqueue(new PendingObservation(FloorToFiveMinutes(observedAtUtc), account, characterId,
                characterName, new ActionTimingFeature(last, null, chain), false));
        }

        private static void BuildBuckets(
            IEnumerable<PendingObservation> observations,
            out List<DbActionTimingActionBucket> actions,
            out List<DbActionTimingPairBucket> pairs,
            out List<DbActionTimingChainBucket> chains)
        {
            var actionGroups = new Dictionary<ActionBucketKey, ActionBucketTotals>();
            var pairGroups = new Dictionary<PairBucketKey, PairBucketTotals>();
            var chainGroups = new Dictionary<ChainBucketKey, ChainBucketTotals>();

            foreach (PendingObservation observation in observations)
            {
                ActionTimingFeature feature = observation.Feature;
                if (observation.CountSample)
                {
                    var actionKey = new ActionBucketKey(
                        observation.BucketStart,
                        observation.AccountName,
                        observation.CharacterID,
                        observation.CharacterName,
                        feature.Sample.SessionId ?? string.Empty,
                        feature.Sample.Action.ToString(),
                        feature.Sample.Action.Name ?? string.Empty);
                    if (!actionGroups.TryGetValue(actionKey, out ActionBucketTotals actionTotals))
                    {
                        actionTotals = new ActionBucketTotals();
                        actionGroups[actionKey] = actionTotals;
                    }
                    actionTotals.Attempts++;
                    if (feature.Sample.Outcome == ActionTimingOutcome.Accepted)
                        actionTotals.Accepted++;
                    else if (feature.Sample.Outcome == ActionTimingOutcome.Rejected)
                        actionTotals.Rejected++;
                }

                if (feature.Pair is { } pair && ActionTimingStoragePolicy.DifferentActions(pair.Initiator, pair.Follower))
                {
                    var pairKey = new PairBucketKey(
                        observation.BucketStart,
                        observation.AccountName,
                        observation.CharacterID,
                        observation.CharacterName,
                        feature.Sample.SessionId ?? string.Empty,
                        pair.Initiator.ToString(),
                        pair.Follower.ToString(),
                        pair.Initiator.Name ?? string.Empty,
                        pair.Follower.Name ?? string.Empty);
                    if (!pairGroups.TryGetValue(pairKey, out PairBucketTotals pairTotals))
                    {
                        pairTotals = new PairBucketTotals();
                        pairGroups[pairKey] = pairTotals;
                    }
                    pairTotals.Record(pair);
                }

                if (feature.CompletedChain is { } chain && ActionTimingStoragePolicy.HasDifferentActions(chain.Actions))
                {
                    string actionChain = string.Join(" → ", Array.ConvertAll(chain.Actions, action => action.ToString()));
                    var chainKey = new ChainBucketKey(
                        observation.BucketStart,
                        observation.AccountName,
                        observation.CharacterID,
                        observation.CharacterName,
                        chain.SessionId,
                        actionChain);
                    if (!chainGroups.TryGetValue(chainKey, out ChainBucketTotals chainTotals))
                    {
                        chainTotals = new ChainBucketTotals(chain.Actions, chain.GapsMs.Length);
                        chainGroups[chainKey] = chainTotals;
                    }
                    chainTotals.Record(chain);
                }
            }

            actions = new List<DbActionTimingActionBucket>(actionGroups.Count);
            foreach ((ActionBucketKey key, ActionBucketTotals totals) in actionGroups)
            {
                actions.Add(new DbActionTimingActionBucket
                {
                    BucketStart = key.BucketStart,
                    AccountName = key.AccountName,
                    CharacterID = key.CharacterID,
                    CharacterName = key.CharacterName,
                    SessionID = key.SessionId,
                    ActionKey = key.ActionKey,
                    ActionName = key.ActionName,
                    AttemptCount = totals.Attempts,
                    AcceptedCount = totals.Accepted,
                    RejectedCount = totals.Rejected,
                    ModelVersion = ModelVersion
                });
            }

            pairs = new List<DbActionTimingPairBucket>(pairGroups.Count);
            foreach ((PairBucketKey key, PairBucketTotals totals) in pairGroups)
            {
                pairs.Add(new DbActionTimingPairBucket
                {
                    BucketStart = key.BucketStart,
                    AccountName = key.AccountName,
                    CharacterID = key.CharacterID,
                    CharacterName = key.CharacterName,
                    SessionID = key.SessionId,
                    PairHash = HashPair(key.InitiatorKey, key.FollowerKey),
                    InitiatorKey = key.InitiatorKey,
                    FollowerKey = key.FollowerKey,
                    InitiatorName = key.InitiatorName,
                    FollowerName = key.FollowerName,
                    PairCount = totals.Count,
                    AcceptedPairCount = totals.AcceptedCount,
                    GapSumMs = totals.GapSum,
                    GapSquareSum = totals.GapSquareSum,
                    MinimumGapMs = totals.MinimumGap,
                    MaximumGapMs = totals.MaximumGap,
                    Gap0To20Count = totals.Gap0To20,
                    Gap21To50Count = totals.Gap21To50,
                    Gap51To100Count = totals.Gap51To100,
                    Gap101To200Count = totals.Gap101To200,
                    Gap201To350Count = totals.Gap201To350,
                    ClientClockCount = totals.ClientClockCount,
                    ContinuousSequenceCount = totals.ContinuousSequenceCount,
                    ModelVersion = ModelVersion
                });
            }

            chains = new List<DbActionTimingChainBucket>(chainGroups.Count);
            foreach ((ChainBucketKey key, ChainBucketTotals totals) in chainGroups)
            {
                chains.Add(new DbActionTimingChainBucket
                {
                    BucketStart = key.BucketStart,
                    AccountName = key.AccountName,
                    CharacterID = key.CharacterID,
                    CharacterName = key.CharacterName,
                    SessionID = key.SessionId,
                    ChainHash = HashValue(key.ActionChain),
                    ActionChain = key.ActionChain,
                    ActionNamesJson = JsonSerializer.Serialize(
                        Array.ConvertAll(totals.Actions, action => action.Name ?? string.Empty)),
                    ActionCount = totals.StepGapSums.Length + 1,
                    OccurrenceCount = totals.Count,
                    AcceptedCount = totals.AcceptedCount,
                    DurationSumMs = totals.DurationSum,
                    DurationSquareSum = totals.DurationSquareSum,
                    MinimumDurationMs = totals.MinimumDuration,
                    MaximumDurationMs = totals.MaximumDuration,
                    StepGapSumsJson = JsonSerializer.Serialize(totals.StepGapSums),
                    StepGapSquareSumsJson = JsonSerializer.Serialize(totals.StepGapSquareSums),
                    ModelVersion = ModelVersion
                });
            }
        }

        private static void AddBatch<T>(
            ICollection<T> records,
            ActionTimingQueue<T> retryQueue,
            string description)
            where T : DataObject
        {
            if (records.Count == 0)
                return;

            try
            {
                if (GameServer.Database.AddObject(records))
                    return;
                Log.Warn($"Batch insert returned false for {records.Count} {description}.");
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to batch insert {records.Count} {description}.", ex);
            }

            foreach (T record in records)
                retryQueue.Enqueue(record);
        }

        private static void DeleteExpiredRawEvidence()
        {
            // Each tick removes a bounded batch using existing StartedAt/CaptureID indexes.
            // Apply the new seven-day limit to existing captures as well as newly created ones.
            GameServer.Database.ExecuteNonQuery(
                "DELETE FROM actiontimingcaptureevent WHERE CaptureID IN " +
                "(SELECT ID FROM (SELECT ID FROM actiontimingcapture WHERE StartedAt < " +
                "DATE_SUB(UTC_TIMESTAMP(), INTERVAL 7 DAY) ORDER BY StartedAt LIMIT 20) expired) LIMIT 5000");
            GameServer.Database.ExecuteNonQuery(
                "DELETE FROM actiontimingcapture WHERE StartedAt < DATE_SUB(UTC_TIMESTAMP(), INTERVAL 7 DAY) " +
                "AND NOT EXISTS (SELECT 1 FROM actiontimingcaptureevent e WHERE e.CaptureID = actiontimingcapture.ID) LIMIT 100");
            GameServer.Database.ExecuteNonQuery(
                "DELETE FROM actiontimingactionbucket WHERE BucketStart < DATE_SUB(UTC_TIMESTAMP(), INTERVAL 30 DAY) LIMIT 5000");
            GameServer.Database.ExecuteNonQuery(
                "DELETE FROM actiontimingpairbucket WHERE BucketStart < DATE_SUB(UTC_TIMESTAMP(), INTERVAL 30 DAY) LIMIT 5000");
            GameServer.Database.ExecuteNonQuery(
                "DELETE FROM actiontimingchainbucket WHERE BucketStart < DATE_SUB(UTC_TIMESTAMP(), INTERVAL 30 DAY) LIMIT 5000");
            GameServer.Database.ExecuteNonQuery(
                "DELETE FROM actiontimingrisksnapshot WHERE CalculatedAt < DATE_SUB(UTC_TIMESTAMP(), INTERVAL 30 DAY) LIMIT 5000");
        }

        private static DateTime FloorToFiveMinutes(DateTime value)
        {
            DateTime utc = value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
            return new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute / 5 * 5, 0, DateTimeKind.Utc);
        }

        private static string HashPair(string initiator, string follower)
            => HashValue($"{initiator}>{follower}");

        private static string HashValue(string value)
        {
            byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(value));
            return Convert.ToHexString(digest);
        }

        private static bool HasPending() =>
            !Pending.IsEmpty
            || !PendingActionBuckets.IsEmpty
            || !PendingPairBuckets.IsEmpty
            || !PendingChainBuckets.IsEmpty
            || !PendingCaptures.IsEmpty
            || !PendingCaptureEvents.IsEmpty;

        private sealed class ActionBucketTotals
        {
            public int Attempts;
            public int Accepted;
            public int Rejected;
        }

        private sealed class PairBucketTotals
        {
            public int Count;
            public int AcceptedCount;
            public long GapSum;
            public double GapSquareSum;
            public int MinimumGap = int.MaxValue;
            public int MaximumGap;
            public int Gap0To20;
            public int Gap21To50;
            public int Gap51To100;
            public int Gap101To200;
            public int Gap201To350;
            public int ClientClockCount;
            public int ContinuousSequenceCount;

            public void Record(ActionTimingPair pair)
            {
                Count++;
                if (pair.BothAccepted) AcceptedCount++;
                GapSum += pair.GapMs;
                GapSquareSum += (double)pair.GapMs * pair.GapMs;
                MinimumGap = Math.Min(MinimumGap, pair.GapMs);
                MaximumGap = Math.Max(MaximumGap, pair.GapMs);
                if (pair.GapMs <= 20) Gap0To20++;
                else if (pair.GapMs <= 50) Gap21To50++;
                else if (pair.GapMs <= 100) Gap51To100++;
                else if (pair.GapMs <= 200) Gap101To200++;
                else Gap201To350++;
                if (pair.UsedClientClock) ClientClockCount++;
                if (pair.SequenceContinuous) ContinuousSequenceCount++;
            }
        }

        private sealed class ChainBucketTotals
        {
            public int Count;
            public int AcceptedCount;
            public long DurationSum;
            public double DurationSquareSum;
            public int MinimumDuration = int.MaxValue;
            public int MaximumDuration;
            public long[] StepGapSums { get; }
            public double[] StepGapSquareSums { get; }
            public ActionTimingKey[] Actions { get; }

            public ChainBucketTotals(ActionTimingKey[] actions, int stepCount)
            {
                Actions = actions;
                StepGapSums = new long[stepCount];
                StepGapSquareSums = new double[stepCount];
            }

            public void Record(ActionTimingChain chain)
            {
                Count++;
                if (chain.AllAccepted) AcceptedCount++;
                int duration = chain.TotalDurationMs;
                DurationSum += duration;
                DurationSquareSum += (double)duration * duration;
                MinimumDuration = Math.Min(MinimumDuration, duration);
                MaximumDuration = Math.Max(MaximumDuration, duration);
                for (int i = 0; i < chain.GapsMs.Length; i++)
                {
                    int gap = chain.GapsMs[i];
                    StepGapSums[i] += gap;
                    StepGapSquareSums[i] += (double)gap * gap;
                }
            }
        }

        private readonly record struct PendingObservation(
            DateTime BucketStart,
            string AccountName,
            string CharacterID,
            string CharacterName,
            ActionTimingFeature Feature,
            bool CountSample = true);
        private readonly record struct ActionBucketKey(
            DateTime BucketStart,
            string AccountName,
            string CharacterID,
            string CharacterName,
            string SessionId,
            string ActionKey,
            string ActionName);
        private readonly record struct PairBucketKey(
            DateTime BucketStart,
            string AccountName,
            string CharacterID,
            string CharacterName,
            string SessionId,
            string InitiatorKey,
            string FollowerKey,
            string InitiatorName,
            string FollowerName);
        private readonly record struct ChainBucketKey(
            DateTime BucketStart,
            string AccountName,
            string CharacterID,
            string CharacterName,
            string SessionId,
            string ActionChain);

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args) => Shutdown();
    }
}
