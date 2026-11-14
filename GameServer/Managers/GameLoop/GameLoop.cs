using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Blackthorn.GS;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using DOL.Logging;
using ECS.Debug;

namespace DOL.GS
{
    public static class GameLoop
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public const string THREAD_NAME = "GameLoop";

        private static Thread _gameLoopThread;
        private static TickExecutor _tickExecutor;
        private static GameLoopTickPacer _tickPacer;
        private static bool _init;
        private static bool _running;
        private static bool _manualMode;
        private static List<TickState> _tickSequence;

        public static int DegreeOfParallelism { get; } = Environment.ProcessorCount;
        public static double TickDuration { get; private set; }
        public static long GameLoopTime { get; private set; }
        public static IGameService ActiveService { get; private set; }
        public static bool IsCurrentThread => Thread.CurrentThread == _gameLoopThread;
        public static bool IsManualMode => _manualMode;

        // [BT]
        public static int BusyWaitThresholdMs => _tickPacer?.BusyWaitThreshold ?? 0;
        public static bool LogWaitTiming
        {
            get => _tickPacer?.LogWaitTiming ?? false;
            set
            {
                if (_tickPacer != null)
                    _tickPacer.LogWaitTiming = value;
            }
        }

        public static bool Init()
        {
            if (Volatile.Read(ref _running) || Interlocked.CompareExchange(ref _init, true, false))
                return false;

            TickDuration = 1000.0 / Properties.GAME_LOOP_TICK_RATE;

            _gameLoopThread = new(new ThreadStart(Run))
            {
                Name = THREAD_NAME,
                IsBackground = true
            };
            _tickPacer = new(TickDuration);

            TickExecutorInitParams initParams = new(
                static _ => GameServer.Instance.Stop(),
                static () => GameLoopTime);

            if (DegreeOfParallelism == 1)
                _tickExecutor = new SerialTickExecutor(initParams);
            else
                _tickExecutor = new ParallelTickExecutor(DegreeOfParallelism, THREAD_NAME, initParams);

            BuildTickSequence();
            return true;
        }

        public static void Start()
        {
            if (!Volatile.Read(ref _init))
                throw new InvalidOperationException("Game loop is not initialized.");

            if (Interlocked.CompareExchange(ref _running, true, false))
                throw new InvalidOperationException("Game loop is already running.");

            _gameLoopThread.Start();
            _tickPacer.Start();
        }

        public static void Stop()
        {
            if (!Interlocked.CompareExchange(ref _running, false, true))
                return;

            if (Thread.CurrentThread != _gameLoopThread && _gameLoopThread.IsAlive)
                _gameLoopThread.Join();

            _tickPacer.Stop();
            _tickExecutor.Dispose();
        }

        /// <summary>
        /// Runs the production tick sequence under caller-controlled time. Headless
        /// tests default to one worker and may opt into the production parallel scheduler;
        /// manual execution cannot overlap the live loop.
        /// </summary>
        public static IDisposable BeginManualMode(long initialTime = 0, int degreeOfParallelism = 1)
        {
            if (Volatile.Read(ref _running))
                throw new InvalidOperationException("Manual game-loop mode cannot run while the live game loop is active.");
            if (_manualMode)
                throw new InvalidOperationException("Manual game-loop mode is already active.");
            if (initialTime < 0)
                throw new ArgumentOutOfRangeException(nameof(initialTime));
            if (degreeOfParallelism < 1)
                throw new ArgumentOutOfRangeException(nameof(degreeOfParallelism));

            long previousTime = GameLoopTime;
            Thread previousThread = _gameLoopThread;
            double previousTickDuration = TickDuration;
            _manualMode = true;
            _gameLoopThread = Thread.CurrentThread;
            GameLoopTime = initialTime;
            int tickRate = Properties.GAME_LOOP_TICK_RATE > 0 ? Properties.GAME_LOOP_TICK_RATE : 30;
            TickDuration = 1000.0 / tickRate;

            try
            {
                TickExecutorInitParams initParams = new(
                    static _ => GameServer.Instance.Stop(),
                    static () => GameLoopTime);
                _tickExecutor = degreeOfParallelism == 1
                    ? new SerialTickExecutor(initParams)
                    : new ParallelTickExecutor(degreeOfParallelism, THREAD_NAME, initParams);
                _tickExecutor.Start();
                if (_tickSequence == null)
                    BuildTickSequence();
                return new ManualModeScope(previousTime, previousThread, previousTickDuration);
            }
            catch
            {
                _tickExecutor?.Dispose();
                _tickExecutor = null;
                GameLoopTime = previousTime;
                _gameLoopThread = previousThread;
                TickDuration = previousTickDuration;
                _manualMode = false;
                throw;
            }
        }

        public static int AdvanceManualBy(TimeSpan duration)
        {
            if (!_manualMode)
                throw new InvalidOperationException("Manual game-loop mode is not active.");
            if (duration < TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(duration));

            long milliseconds = checked((long)duration.TotalMilliseconds);
            long targetTime = checked(GameLoopTime + milliseconds);
            long tickStep = Math.Max(1, (long)Math.Ceiling(TickDuration));
            int ticks = 0;

            while (GameLoopTime < targetTime)
            {
                GameLoopTime = Math.Min(targetTime, GameLoopTime + tickStep);
                TickServices();
                ticks++;
            }

            return ticks;
        }

        public static List<(int, double)> GetAverageTps()
        {
            return _tickPacer?.Stats?.GetAverageTicks() ?? [];
        }

        public static void ExecuteView<T>(in ServiceObjectView<T> view, Action<T> action) where T : class, IServiceObject
        {
            _tickExecutor.ExecuteView(view, action);
        }

        public static void ExecuteForEach<T>(List<T> items, int toExclusive, Action<T> action)
        {
            _tickExecutor.ExecuteForEach(items, toExclusive, action);
        }

        public static void ExecuteForEachSharded<T>(List<T>[] shards, int[] shardStartIndices, int totalCount, Action<T> action)
        {
            _tickExecutor.ExecuteForEachSharded(shards, shardStartIndices, totalCount, action);
        }

        public static T GetObjectForTick<T>() where T : ITickPooledObject<T>, new()
        {
            return _tickExecutor != null ? _tickExecutor.GetObjectForTick<T>() : new();
        }

        public static List<T> GetListForTick<T>() where T : ITickPooledList<T>
        {
            return _tickExecutor != null ? _tickExecutor.GetListForTick<T>() : new();
        }

        private static void Run()
        {
            _tickExecutor.Start(); // Must be done from the game loop thread.

            while (Volatile.Read(ref _running))
            {
                try
                {
                    TickServices();
                    GameLoopTime = _tickPacer.WaitForNextTick();
                }
                catch (Exception e)
                {
                    if (log.IsFatalEnabled)
                        log.Fatal($"Critical error encountered in {nameof(GameLoop)}: {e}");

                    GameServer.Instance.Stop();
                    break;
                }
            }

            if (log.IsInfoEnabled)
                log.Info($"Thread \"{Thread.CurrentThread.Name}\" is stopping");
        }

        private static void TickServices()
        {
            Diagnostics.StartPerfCounter(THREAD_NAME);
            TickRecorder.BeginTick();

            for (int i = 0; i < _tickSequence.Count; i++)
            {
                TickState tickState = _tickSequence[i];
                SynchronizationContext prevCtx = SynchronizationContext.Current;
                GameServiceSynchronizationContext newCtx = tickState.ServiceContext;
                SynchronizationContext.SetSynchronizationContext(newCtx);
                ActiveService = newCtx.TargetService;
                Diagnostics.StartPerfCounter(tickState.ProfileKey);
                TickRecorder.BeginStep(i);

                try
                {
                    tickState.TickAction();
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(prevCtx);
                    TickRecorder.EndStep(i);
                    Diagnostics.StopPerfCounter(tickState.ProfileKey);
                    ActiveService = null;
                }
            }

            Diagnostics.StopPerfCounter(THREAD_NAME);
            TickRecorder.EndTick();
            Diagnostics.Tick();
        }

        private static void BuildTickSequence()
        {
            _tickSequence = new();

            AddStep(GameLoopService.Instance, GameLoopService.Instance.Tick);
            AddStep(TriggerWriteService.Instance, TriggerWriteService.Instance.Tick);
            AddStep(TimerService.Instance, TimerService.Instance.Tick);
            AddStep(ClientService.Instance, ClientService.Instance.BeginTick);
            AddStep(NpcService.Instance, NpcService.Instance.Tick);
            AddStep(AttackService.Instance, AttackService.Instance.Tick);
            AddStep(CastingService.Instance, CastingService.Instance.Tick);
            AddStep(EffectService.Instance, EffectService.Instance.Tick);
            AddStep(EffectListService.Instance, EffectListService.Instance.BeginTick);
            AddStep(EffectListService.Instance, EffectListService.Instance.EndTick);
            AddStep(MovementService.Instance, MovementService.Instance.Tick);
            AddStep(QuestDirectorEventService.Instance, QuestDirectorEventService.Instance.Tick);
            AddStep(CraftingService.Instance, CraftingService.Instance.Tick);
            AddStep(CampfireExpiryService.Instance, CampfireExpiryService.Instance.Tick);
            AddStep(ReaperService.Instance, ReaperService.Instance.Tick);
            AddStep(ZoneService.Instance, ZoneService.Instance.Tick);

            // [BT] Blackthorn services start.
            AddStep(ThidrankiParticipationService.Instance, ThidrankiParticipationService.Instance.Tick);
            AddStep(FrontierParticipationService.Instance, FrontierParticipationService.Instance.Tick);
            AddStep(RvrQueueService.Instance, RvrQueueService.Instance.Tick);
            AddStep(FrontierPortalService.Instance, FrontierPortalService.Instance.Tick);
            AddStep(KeepReforgeResourceSpawnService.Instance, KeepReforgeResourceSpawnService.Instance.Tick);
            AddStep(FrontierCashoutService.Instance, FrontierCashoutService.Instance.Tick);
            AddStep(KeepSiegeService.Instance, KeepSiegeService.Instance.Tick);
            AddStep(LFGPostingService.Instance, LFGPostingService.Instance.Tick);
            AddStep(ContenderService.Instance, ContenderService.Instance.Tick);
            AddStep(TaskmasterService.Instance, TaskmasterService.Instance.Tick); // [BT] disabled pending taskmaster bug patch
            AddStep(FakePlayerService.Instance, FakePlayerService.Instance.Tick);
            AddStep(Bots.BotService.Instance, Bots.BotService.Instance.Tick);
            AddStep(BountyService.Instance, BountyService.Instance.Tick);
            AddStep(BattleGuardianService.Instance, BattleGuardianService.Instance.Tick);
            AddStep(MobDeathTrackingService.Instance, MobDeathTrackingService.Instance.Tick);
            AddStep(XpChargeService.Instance, XpChargeService.Instance.Tick);
            AddStep(PvPFightTrackingService.Instance, PvPFightTrackingService.Instance.Tick);
            AddStep(EloRatingService.Instance, EloRatingService.Instance.Tick);
            AddStep(EchoService.Instance, EchoService.Instance.Tick);
            AddStep(TimeTrialService.Instance, TimeTrialService.Instance.Tick);
            // [BT] Blackthorn services end.


            AddStep(ClientService.Instance, ClientService.Instance.EndTick);
            AddStep(RolloverSchedulerService.Instance, RolloverSchedulerService.Instance.Tick);

            // The following services tick via RolloverSchedulerService.
            // PeriodicQuestService.Initialize(); [BT] Disabled.
            HouseRentService.Initialize();
            GravestoneService.Initialize();

            TickRecorder.SetSteps(_tickSequence.ConvertAll(static step => step.ProfileKey));

            static void AddStep(IGameService service, Action action)
            {
                string methodName = action.Method.Name;
                string profileKey = methodName == nameof(IGameService.Tick) ? service.ServiceName : $"{service.ServiceName}.{methodName}";
                GameServiceSynchronizationContext serviceContext = GameServiceContext.GetContextFor(service);
                _tickSequence.Add(new(action, profileKey, serviceContext));
            }
        }

        private sealed class ManualModeScope : IDisposable
        {
            private readonly long _previousTime;
            private readonly Thread _previousThread;
            private readonly double _previousTickDuration;
            private bool _disposed;

            public ManualModeScope(long previousTime, Thread previousThread, double previousTickDuration)
            {
                _previousTime = previousTime;
                _previousThread = previousThread;
                _previousTickDuration = previousTickDuration;
            }

            public void Dispose()
            {
                if (_disposed)
                    return;

                _tickExecutor?.Dispose();
                _tickExecutor = null;
                ActiveService = null;
                GameLoopTime = _previousTime;
                _gameLoopThread = _previousThread;
                TickDuration = _previousTickDuration;
                _manualMode = false;
                _disposed = true;
            }
        }

        private sealed class TickState
        {
            public readonly Action TickAction;
            public readonly string ProfileKey;
            public readonly GameServiceSynchronizationContext ServiceContext;

            public TickState(Action tickAction, string profileKey, GameServiceSynchronizationContext serviceContext)
            {
                TickAction = tickAction;
                ProfileKey = profileKey;
                ServiceContext = serviceContext;
            }
        }
    }
}
