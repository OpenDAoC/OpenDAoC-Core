using System;
using System.Collections.Concurrent;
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
        private static readonly Lock _startLock = new();
        private static Thread _thread;

        /// <summary>False runs every write at once on the caller's thread (tests, shutdown).</summary>
        public static bool InBackground { get; set; } = true;

        /// <summary>Writes waiting, for /autobot and diagnostics.</summary>
        public static int Pending => _queue.Count;

        /// <summary>True on the writer thread itself, where writes run directly.</summary>
        public static bool OnWriterThread => _thread != null && Thread.CurrentThread == _thread;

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
            try
            {
                write();
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error("Bot database write failed", e);
            }
        }
    }
}
