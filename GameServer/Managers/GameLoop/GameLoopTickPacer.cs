using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using DOL.Logging;

namespace DOL.GS
{
    public sealed class GameLoopTickPacer
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private const bool DYNAMIC_BUSY_WAIT_THRESHOLD = true;

        private double _tickDuration;
        private bool _running;
        private Thread _busyWaitThresholdThread;
        private int _busyWaitThreshold;
        private bool _logWaitTiming;

        private double _gameLoopTime;
        private double _totalElapsedTime;
        private Stopwatch _stopwatch;

        public GameLoopTickPacerStats Stats { get; private set; }
        public int BusyWaitThreshold => Volatile.Read(ref _busyWaitThreshold);
        public bool LogWaitTiming
        {
            get => Volatile.Read(ref _logWaitTiming);
            set => Volatile.Write(ref _logWaitTiming, value);
        }

        public GameLoopTickPacer(double tickDuration)
        {
            if (tickDuration <= 0)
                throw new ArgumentOutOfRangeException(nameof(tickDuration), "Tick duration must be a positive value.");

            _tickDuration = tickDuration;
        }

        public void Start()
        {
            if (_running)
                return;

            _running = true;

            if (DYNAMIC_BUSY_WAIT_THRESHOLD && Environment.ProcessorCount > 1)
            {
                _busyWaitThresholdThread = new(new ThreadStart(UpdateBusyWaitThreshold))
                {
                    Name = $"{GameLoop.THREAD_NAME}_BusyWaitThreshold",
                    Priority = ThreadPriority.AboveNormal,
                    IsBackground = true
                };
                _busyWaitThresholdThread.Start();
            }

            Stats = new([60000, 30000, 10000], 1000.0 / _tickDuration);
            _stopwatch = Stopwatch.StartNew();
        }

        public void Stop()
        {
            if (_busyWaitThresholdThread == null)
                return;

            _running = false;

            if (_busyWaitThresholdThread != Thread.CurrentThread && _busyWaitThresholdThread.IsAlive)
                _busyWaitThresholdThread.Interrupt(); // This thread sleeps for a long time, let's not wait for it to finish.

            _busyWaitThresholdThread = null;
        }

        public long WaitForNextTick()
        {
            int sleepFor = (int) (_tickDuration - _stopwatch.Elapsed.TotalMilliseconds);
            int busyWaitThreshold = _busyWaitThreshold;

            if (sleepFor >= busyWaitThreshold)
                Thread.Sleep(sleepFor - busyWaitThreshold);

            LogWaitTimingSnapshot("after sleep", busyWaitThreshold);

            if (_tickDuration > _stopwatch.Elapsed.TotalMilliseconds)
            {
                // Any small number will do here. Technically, this could be 0.
                // If the game loop appears to overshoot the tick duration for no reason, this can be reduced even further.
                while (_tickDuration > _stopwatch.Elapsed.TotalMilliseconds)
                    Thread.SpinWait(10);
            }

            LogWaitTimingSnapshot("after spinwait", busyWaitThreshold);

            double elapsedTime = _stopwatch.Elapsed.TotalMilliseconds;
            _totalElapsedTime += elapsedTime;
            _stopwatch.Restart();

            // In case the game loop is running faster than the tick rate. We don't want things to run faster than intended.
            _gameLoopTime += elapsedTime < _tickDuration ? elapsedTime : _tickDuration;
            Stats.RecordTick(_totalElapsedTime);
            return (long) _gameLoopTime;
        }

        private void LogWaitTimingSnapshot(string stage, int busyWaitThreshold)
        {
            if (!LogWaitTiming || !log.IsInfoEnabled)
                return;

            double remaining = _tickDuration - _stopwatch.Elapsed.TotalMilliseconds;
            log.Info($"{nameof(GameLoopTickPacer)} {stage}: remaining={remaining:0.###}ms, busyWaitThreshold={busyWaitThreshold}ms");
        }

        private void UpdateBusyWaitThreshold()
        {
            int maxIteration = 10;
            int sleepFor = 1;
            int pauseFor = 10000;
            Stopwatch stopwatch = new();
            stopwatch.Start();

            try
            {
                while (Volatile.Read(ref _running))
                {
                    double start;
                    double overSleptFor;
                    double highest = 0;

                    for (int i = 0; i < maxIteration; i++)
                    {
                        start = stopwatch.Elapsed.TotalMilliseconds;
                        Thread.Sleep(sleepFor);
                        overSleptFor = stopwatch.Elapsed.TotalMilliseconds - start - sleepFor;

                        if (highest < overSleptFor)
                            highest = overSleptFor;
                    }

                    _busyWaitThreshold = (int) Math.Max(0, Math.Ceiling(highest));
                    Thread.Sleep(pauseFor);
                }
            }
            catch (ThreadInterruptedException)
            {
                if (log.IsWarnEnabled)
                    log.Warn($"Thread \"{Thread.CurrentThread.Name}\" was interrupted");
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Critical error encountered in {nameof(GameLoopTickPacer)}: {e}");
            }

            if (log.IsInfoEnabled)
                log.Info($"Thread \"{Thread.CurrentThread.Name}\" is stopping");
        }
    }
}
