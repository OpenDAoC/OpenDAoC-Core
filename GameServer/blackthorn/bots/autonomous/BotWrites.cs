using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Database writes for autonomous bots, done on one background thread in the order they were asked
    /// for, so the game loop never waits on the database. The server's own periodic player save already
    /// runs off the game loop the same way. Tests and shutdown write synchronously.
    /// </summary>
    public static class BotWrites
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private static readonly BlockingCollection<Action> _queue = new();
        private static readonly Dictionary<string, Action> _latest = new(StringComparer.Ordinal);
        private static readonly Lock _latestLock = new();
        private static readonly Lock _startLock = new();
        private static Thread _thread;
        [ThreadStatic]
        private static bool _runningWrite;
        private const int BestEffortQueueLimit = 4096;
        private static int _bestEffortPending;

        /// <summary>False runs every write at once on the caller's thread (tests, shutdown).</summary>
        public static bool InBackground { get; set; } = true;

        /// <summary>Writes waiting, for /autobot and diagnostics.</summary>
        public static int Pending => _queue.Count;

        /// <summary>Newest coalesced writes waiting for their dispatch entry to run.</summary>
        public static int LatestPending
        {
            get
            {
                lock (_latestLock)
                    return _latest.Count;
            }
        }

        /// <summary>True on the writer thread itself, where writes run directly.</summary>
        public static bool OnWriterThread => (_thread != null && Thread.CurrentThread == _thread) || _runningWrite;

        public static void Enqueue(Action write)
        {
            if (!InBackground)
            {
                Run(write);
                return;
            }

            EnsureThread();
            _queue.Add(write);
        }

        /// <summary>
        /// Queues diagnostic work only while the bounded best-effort budget has room.
        /// Losing an incident record under sustained database overload is preferable to retaining
        /// an unbounded chain of closures and database rows.
        /// </summary>
        public static bool TryEnqueue(Action write)
        {
            if (!InBackground)
            {
                Run(write);
                return true;
            }

            if (Interlocked.Increment(ref _bestEffortPending) > BestEffortQueueLimit)
            {
                Interlocked.Decrement(ref _bestEffortPending);
                return false;
            }

            try
            {
                EnsureThread();
                _queue.Add(() =>
                {
                    try { Run(write); }
                    finally { Interlocked.Decrement(ref _bestEffortPending); }
                });
                return true;
            }
            catch
            {
                Interlocked.Decrement(ref _bestEffortPending);
                throw;
            }
        }

        /// <summary>
        /// Queues only the newest write for a stable entity key. Frequent bot saves are state
        /// snapshots, so keeping every intermediate snapshot only retains bots and database rows.
        /// The queue still contains one lightweight dispatch entry per key, preserving the writer's
        /// single-threaded database access while bounding repeated updates.
        /// </summary>
        public static void EnqueueLatest(string key, Action write)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("A coalescing key is required.", nameof(key));

            if (!InBackground)
            {
                lock (_latestLock)
                    _latest.Remove(key);
                Run(write);
                return;
            }

            EnsureThread();
            bool dispatch;
            lock (_latestLock)
            {
                dispatch = !_latest.ContainsKey(key);
                _latest[key] = write;
            }

            if (!dispatch)
                return;

            try
            {
                _queue.Add(() =>
                {
                    Action current = null;
                    lock (_latestLock)
                        _latest.Remove(key, out current);
                    if (current != null)
                        Run(current);
                });
            }
            catch (InvalidOperationException)
            {
                // Shutdown can race a final producer. Do not leave the latest snapshot stranded.
                Action current = null;
                lock (_latestLock)
                    _latest.Remove(key, out current);
                if (current != null)
                    Run(current);
            }
        }

        /// <summary>Runs and removes the newest write for a key before its owner is disposed.</summary>
        internal static void RunLatest(string key)
        {
            if (string.IsNullOrEmpty(key))
                return;

            Action current = null;
            lock (_latestLock)
                _latest.Remove(key, out current);
            if (current != null)
                Run(current);
        }

        /// <summary>Lets the writer finish what is queued, then writes synchronously from then on.</summary>
        public static void Shutdown()
        {
            InBackground = false;
            _queue.CompleteAdding();
            _thread?.Join(TimeSpan.FromSeconds(60));
            Flush();
        }

        /// <summary>Runs every waiting write now, on the caller's thread.</summary>
        public static void Flush()
        {
            while (_queue.TryTake(out Action write))
                Run(write);
        }

        private static void EnsureThread()
        {
            if (_thread != null)
                return;

            lock (_startLock)
            {
                if (_thread != null)
                    return;

                _thread = new Thread(() =>
                {
                    foreach (Action write in _queue.GetConsumingEnumerable())
                        Run(write);
                })
                {
                    Name = "BotWrites",
                    IsBackground = true,
                    Priority = ThreadPriority.BelowNormal
                };
                _thread.Start();
            }
        }

        private static void Run(Action write)
        {
            bool wasRunningWrite = _runningWrite;
            _runningWrite = true;
            try
            {
                write();
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error("Bot database write failed", e);
            }
            finally
            {
                _runningWrite = wasRunningWrite;
            }
        }
    }
}
