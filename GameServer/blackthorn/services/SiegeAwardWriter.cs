using DOL.Database;
using DOL.Events;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace DOL.GS
{
    /// <summary>
    /// Writes siege award and siege record rows on a background thread, so ending a big siege or
    /// paying an hour's installments does not stall the game loop on hundreds of database round trips.
    ///
    /// Callers queue detached copies (<see cref="DbSiegeAward.CopyForWrite"/>), never the live rows,
    /// so the game thread can go on changing a row while an older copy of it is being written. One
    /// drain runs at a time and takes the queue in order, adds before saves, so a row is always
    /// inserted before any update to it and the last queued copy of a row is the one that sticks.
    /// </summary>
    public static class SiegeAwardWriter
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private static readonly ConcurrentQueue<(bool Add, DataObject Row)> _queue = new();
        private static readonly object _drainLock = new();
        private static int _scheduled;

        public static void Add(DbSiegeAward award) => Enqueue(true, award.CopyForWrite());

        public static void Save(DbSiegeAward award) => Enqueue(false, award.CopyForWrite());

        public static void Add(DbSiegeRecord record) => Enqueue(true, record.CopyForWrite());

        public static void Save(DbSiegeRecord record) => Enqueue(false, record.CopyForWrite());

        public static int Pending => _queue.Count;

        /// <summary>Writes everything queued so far before returning. For reads that must see it, tests and shutdown.</summary>
        public static void Flush()
        {
            Drain();
        }

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            Flush();
        }

        private static void Enqueue(bool add, DataObject row)
        {
            _queue.Enqueue((add, row));

            if (Interlocked.CompareExchange(ref _scheduled, 1, 0) == 0)
                Task.Run(DrainScheduled);
        }

        private static void DrainScheduled()
        {
            while (true)
            {
                Drain();
                Volatile.Write(ref _scheduled, 0);

                // Something queued after the drain emptied the queue but before the flag cleared
                // would otherwise wait for the next write.
                if (_queue.IsEmpty || Interlocked.CompareExchange(ref _scheduled, 1, 0) != 0)
                    return;
            }
        }

        private static void Drain()
        {
            lock (_drainLock)
            {
                if (_queue.IsEmpty)
                    return;

                List<DataObject> adds = new();
                List<DataObject> saves = new();

                while (_queue.TryDequeue(out (bool Add, DataObject Row) item))
                    (item.Add ? adds : saves).Add(item.Row);

                try
                {
                    if (adds.Count > 0 && !GameServer.Database.AddObject(adds))
                        log.Error($"[SIEGE AWARD] Some of {adds.Count} siege rows could not be added");

                    if (saves.Count > 0 && !GameServer.Database.SaveObject(saves))
                        log.Error($"[SIEGE AWARD] Some of {saves.Count} siege rows could not be saved");
                }
                catch (Exception ex)
                {
                    log.Error($"[SIEGE AWARD] Writing {adds.Count} new and {saves.Count} changed siege rows failed", ex);
                }
            }
        }
    }
}
