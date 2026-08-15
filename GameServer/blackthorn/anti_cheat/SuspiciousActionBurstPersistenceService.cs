using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.Logging;

namespace DOL.GS.AntiCheat
{
    public static class SuspiciousActionBurstPersistenceService
    {
        private const int FlushIntervalMs = 5_000;
        private const int MaxBatchSize = 500;
        private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly ConcurrentQueue<DbSuspiciousActionBurst> Pending = new();
        private static Timer _flushTimer;
        private static int _isFlushing;

        public static bool Init()
        {
            if (_flushTimer != null)
                return true;

            _flushTimer = new Timer(Flush, null, FlushIntervalMs, FlushIntervalMs);
            Log.Info("SuspiciousActionBurstPersistenceService initialized");
            return true;
        }

        public static void Record(GameClient client, ActionTimingObservation observation)
        {
            GamePlayer player = client?.Player;
            if (player == null || observation == null)
                return;

            Pending.Enqueue(new DbSuspiciousActionBurst
            {
                DetectedAt = DateTime.Now,
                AccountName = client.Account?.Name ?? string.Empty,
                CharacterID = player.DBCharacter?.ObjectId ?? player.InternalID ?? string.Empty,
                CharacterName = player.Name ?? string.Empty,
                ClientVersion = client.Version.ToString(),
                SuspicionScore = Math.Round(observation.Score, 3),
                ActionCount = observation.BurstSize,
                DurationMs = observation.BurstDurationMs,
                UsedClientClock = observation.UsedClientClock,
                Signature = observation.Signature ?? string.Empty,
                Reason = observation.Reason ?? string.Empty,
                RegionID = player.CurrentRegionID,
                ZoneID = player.CurrentZone?.ID ?? 0,
                X = player.X,
                Y = player.Y,
                Z = player.Z
            });
        }

        public static void Shutdown()
        {
            Timer timer = Interlocked.Exchange(ref _flushTimer, null);
            timer?.Change(Timeout.Infinite, Timeout.Infinite);
            timer?.Dispose();
            Flush();
        }

        private static void Flush(object _ = null)
        {
            if (Pending.IsEmpty || Interlocked.Exchange(ref _isFlushing, 1) == 1)
                return;

            List<DbSuspiciousActionBurst> records = new(MaxBatchSize);
            try
            {
                while (records.Count < MaxBatchSize && Pending.TryDequeue(out DbSuspiciousActionBurst record))
                    records.Add(record);

                if (records.Count > 0 && !GameServer.Database.AddObject(records))
                {
                    Log.Warn($"Batch insert returned false for {records.Count} suspicious action bursts.");
                    Requeue(records);
                }
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to batch insert {records.Count} suspicious action bursts.", ex);
                Requeue(records);
            }
            finally
            {
                Interlocked.Exchange(ref _isFlushing, 0);
            }
        }

        private static void Requeue(IEnumerable<DbSuspiciousActionBurst> records)
        {
            foreach (DbSuspiciousActionBurst record in records)
                Pending.Enqueue(record);
        }

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args) => Shutdown();
    }
}
