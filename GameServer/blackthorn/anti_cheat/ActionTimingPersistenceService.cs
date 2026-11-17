using System;
using System.Collections.Generic;
using System.Reflection;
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
        private static readonly ActionTimingQueue<DbActionTimingBurstBucket> PendingBurstBuckets = new();
        private static readonly ActionTimingQueue<DbActionTimingCapture> PendingCaptures = new();
        private static readonly ActionTimingQueue<DbActionTimingCaptureEvent> PendingCaptureEvents = new();
        private static readonly ActionTimingBucketAccumulator Buckets = new();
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
                        capture.Reason.StartsWith("pattern:", StringComparison.Ordinal)
                            || capture.Reason.StartsWith("burst:", StringComparison.Ordinal) || capture.Reason == "baseline"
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
                ForBuckets(feature, Properties.ACTION_TIMING_PAIR_MODEL_ENABLED)));
        }

        /// <summary>
        /// What reaches the summary buckets. Pairs and chains belong to the original pair model
        /// and are only stored when it is switched on; actions, bursts and key holds always are.
        /// </summary>
        public static ActionTimingFeature ForBuckets(ActionTimingFeature feature, bool pairModelEnabled) =>
            pairModelEnabled || (feature.Pair == null && feature.CompletedChain == null)
                ? feature
                : feature with { Pair = null, CompletedChain = null };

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
            if (timer != null)
            {
                if (!timer.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30)))
                {
                    Log.Warn("Action-timing worker did not stop within 30 seconds; shutdown evidence may be incomplete.");
                    return;
                }
            }

            for (int attempt = 0; attempt < 30 && HasPending(); attempt++)
                FlushCore(force: true);

            if (HasPending())
                Log.Warn("Action-timing persistence still has queued records after bounded shutdown flush.");
        }

        private static void Flush(object _ = null) => FlushCore(force: false);

        private static void FlushCore(bool force)
        {
            if (Interlocked.Exchange(ref _isFlushing, 1) != 0)
                return;

            var drained = new List<PendingObservation>(MaxBatchSize);
            var actionBuckets = new List<DbActionTimingActionBucket>();
            var pairBuckets = new List<DbActionTimingPairBucket>();
            var chainBuckets = new List<DbActionTimingChainBucket>();
            var burstBuckets = new List<DbActionTimingBurstBucket>();
            var captures = new List<DbActionTimingCapture>();
            var captureEvents = new List<DbActionTimingCaptureEvent>();
            try
            {
                long drops = Pending.Dropped + PendingActionBuckets.Dropped + PendingPairBuckets.Dropped
                    + PendingChainBuckets.Dropped + PendingBurstBuckets.Dropped + PendingCaptures.Dropped + PendingCaptureEvents.Dropped;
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
                while (burstBuckets.Count < MaxBatchSize && PendingBurstBuckets.TryDequeue(out DbActionTimingBurstBucket burstBucket))
                    burstBuckets.Add(burstBucket);
                while (captures.Count < MaxBatchSize && PendingCaptures.TryDequeue(out DbActionTimingCapture capture))
                    captures.Add(capture);
                while (captureEvents.Count < MaxBatchSize && PendingCaptureEvents.TryDequeue(out DbActionTimingCaptureEvent captureEvent))
                    captureEvents.Add(captureEvent);

                foreach (PendingObservation observation in drained)
                    Buckets.Record(observation.BucketStart, observation.AccountName, observation.CharacterID,
                        observation.CharacterName, observation.Feature, observation.CountSample);

                // A grace flush catches observations queued around the boundary. Do not close buckets
                // while an older backlog remains. Pressure drains still bound memory during overload.
                DateTime before = Pending.IsEmpty
                    ? FloorToFiveMinutes(DateTime.UtcNow.AddMilliseconds(-FlushIntervalMs))
                    : DateTime.MinValue;
                // Bursts first: both drains then judge memory pressure from the same totals.
                burstBuckets.AddRange(Buckets.DrainBursts(before, force && Pending.IsEmpty, MaxBatchSize));
                Buckets.Drain(before, force && Pending.IsEmpty, MaxBatchSize,
                    out List<DbActionTimingActionBucket> actions,
                    out List<DbActionTimingPairBucket> pairs,
                    out List<DbActionTimingChainBucket> chains);
                actionBuckets.AddRange(actions);
                pairBuckets.AddRange(pairs);
                chainBuckets.AddRange(chains);
                AddBatch(actionBuckets, PendingActionBuckets, "action buckets");
                AddBatch(pairBuckets, PendingPairBuckets, "pair buckets");
                AddBatch(chainBuckets, PendingChainBuckets, "chain buckets");
                AddBatch(burstBuckets, PendingBurstBuckets, "burst buckets");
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
            DateTime observedAtUtc, ActionTimingSample last, ActionTimingChain chain, ActionTimingBurst burst = null)
        {
            if (!Properties.ACTION_TIMING_PAIR_MODEL_ENABLED) chain = null;
            if ((chain == null && burst == null) || !Properties.ACTION_TIMING_DETECTION_ENABLED) return;
            Pending.Enqueue(new PendingObservation(FloorToFiveMinutes(observedAtUtc), account, characterId,
                characterName, new ActionTimingFeature(last, null, chain, burst), false));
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
                "DELETE FROM actiontimingburstbucket WHERE BucketStart < DATE_SUB(UTC_TIMESTAMP(), INTERVAL 30 DAY) LIMIT 5000");
            GameServer.Database.ExecuteNonQuery(
                "DELETE FROM actiontimingrisksnapshot WHERE CalculatedAt < DATE_SUB(UTC_TIMESTAMP(), INTERVAL 30 DAY) LIMIT 5000");
        }

        private static DateTime FloorToFiveMinutes(DateTime value)
        {
            DateTime utc = value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
            return new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute / 5 * 5, 0, DateTimeKind.Utc);
        }

        private static bool HasPending() =>
            Buckets.Count != 0
            || !Pending.IsEmpty
            || !PendingActionBuckets.IsEmpty
            || !PendingPairBuckets.IsEmpty
            || !PendingChainBuckets.IsEmpty
            || !PendingBurstBuckets.IsEmpty
            || !PendingCaptures.IsEmpty
            || !PendingCaptureEvents.IsEmpty;

        private readonly record struct PendingObservation(
            DateTime BucketStart,
            string AccountName,
            string CharacterID,
            string CharacterName,
            ActionTimingFeature Feature,
            bool CountSample = true);

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args) => Shutdown();
    }
}
