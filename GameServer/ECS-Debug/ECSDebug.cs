using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using DOL.Database.Diagnostics;
using DOL.Events;
using DOL.GS;
using DOL.GS.Bots;
using DOL.Logging;
using DOL.Timing;
using ECS.Debug;
using Properties = DOL.GS.ServerProperties.Properties;

namespace ECS.Debug
{
    public static class Diagnostics
    {
        private const long PerfSampleIntervalMs = 1000;

        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly JsonSerializerOptions _perfJsonSerializerOptions = new()
        {
            WriteIndented = false
        };

        // Perf counter fields.
        private static Dictionary<string, Stopwatch> _perfCounters = new();
        private static bool _perfCountersEnabled;
        private static long _perfCountersEndTick;
        private static FileStream _perfOutputStream;
        private static Utf8JsonWriter _perfJsonWriter;
        private static bool _perfOutputStreamInitialized;
        private static DateTime _perfSessionStartUtc;
        private static long _perfSessionStartTimestamp;
        private static int _perfSessionPlayersOnlineAtStart;
        private static long _perfSessionMonstersKilled;
        private static long _perfSessionSpellsCast;
        private static long _perfSessionGcPauseDurationStartTicks;
        private static int _perfSessionGcGen0StartCount;
        private static int _perfSessionGcGen1StartCount;
        private static int _perfSessionGcGen2StartCount;
        private static long _perfSessionLockContentionStartCount;
        private static long _perfNextSampleTick;
        private static DateTime _perfSampleLastUtc;
        private static TimeSpan _perfSampleLastCpuTime;
        private static Process _perfProcess;
        private static long _perfSampleLastAllocatedBytes;
        private static long _perfSampleLastThreadPoolCompleted;
        // A work item queued each sample: how long it waited to run is how starved the thread pool is
        // (API requests and the game loop's own async work queue there behind each other).
        private static long _threadPoolProbeQueuedAt;
        private static double _threadPoolProbeDelayMs;
        private static long _perfSampleLastGcPauseDurationTicks;
        private static int _perfSampleLastGcGen0Count;
        private static int _perfSampleLastGcGen1Count;
        private static int _perfSampleLastGcGen2Count;
        private static LatestCounterJson[] _perfLatestCounterSamples = [];
        private static Dictionary<DatabaseDiagnosticKey, DatabaseDiagnosticSnapshot> _perfSampleLastDatabaseSnapshots = new();
        private static readonly Dictionary<string, RollingPerfStats> _perfSampleCounterStats = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, RollingPerfStats> _perfSessionCounterStats = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, ApiEndpointPerfStats> _perfApiEndpointStats = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Lock _perfApiEndpointCountsLock = new();
        private static readonly Lock _perfCountersLock = new();
        private static readonly PostedActionPerfCollector _postedActionPerfCollector = new();
        private static readonly LongOperationPerfCollector _longOperationPerfCollector = new();

        // GameEventMgr Notify profiling fields.
        private static SortedDictionary<string, List<double>> _gameEventMgrNotifyTimes = new();
        private static bool _gameEventMgrNotifyProfilingEnabled;
        private static int _gameEventMgrNotifyTimerInterval;
        private static long _gameEventMgrNotifyTimerStartTick;
        private static readonly Lock _gameEventMgrNotifyLock = new();

        // State management for delayed start/stop.
        private static StateChangeRequest _perfCountersStateRequest = StateChangeRequest.None;
        private static bool _serviceObjectCountRequest;
        private static StateChangeRequest _notifyProfilingStateRequest = StateChangeRequest.None;
        private static int _notifyProfilingIntervalRequest;

        public static bool CheckServiceObjectCount { get; private set; }
        // Off by default: two clock reads per entity per service per tick cost about a tenth of the game
        // loop with thousands of players. /diag tick on turns it on when needed.
        public static bool EnableTickProfiling { get; set; } = false;
        public static int LongTickThreshold { get; set; } = 25;
        public static bool IsPerfCountersEnabled => _perfCountersEnabled;
        public static string BuildVersion { get; } =
            typeof(GameServer).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ??
            typeof(GameServer).Assembly.GetName().Version?.ToString();

        public static void PrintServiceObjectCount(string serviceName, ref int nonNull, int total)
        {
            log.Debug($"==== {FormatCount(nonNull),-4} / {FormatCount(total),4} non-null objects in {serviceName}'s list ====");
            nonNull = 0;

            static string FormatCount(int count)
            {
                return count >= 1000000 ? (count / 1000000.0).ToString("G3") + "M" :
                    count >= 1000 ? (count / 1000.0).ToString("G3") + "K" :
                    count.ToString();
            }
        }

        public static void Tick()
        {
            try
            {
                ReportPerfCounters();
                CheckServiceObjectCount = false;
                ReportGameEventMgrNotifyTimes();

                // Handle new requests to change diagnostic states for the next tick.
                HandlePendingRequests();
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error("An error occurred during diagnostics tick processing.", e);
            }
        }

        public static void StartPerfCounter(string uniqueID)
        {
            if (!_perfCountersEnabled)
                return;

            if (!_perfOutputStreamInitialized)
                InitializePerfSession();

            lock (_perfCountersLock)
            {
                if (_perfCounters.TryGetValue(uniqueID, out Stopwatch stopwatch))
                    stopwatch.Restart();
                else
                    _perfCounters.Add(uniqueID, Stopwatch.StartNew());
            }
        }

        public static void StopPerfCounter(string uniqueID)
        {
            if (!_perfCountersEnabled)
                return;

            lock (_perfCountersLock)
            {
                if (_perfCounters.TryGetValue(uniqueID, out Stopwatch stopwatch))
                {
                    stopwatch.Stop();
                    RecordCounterMeasurement(uniqueID, stopwatch.Elapsed.TotalMilliseconds);
                }
            }
        }

        /// <summary>A per-call timestamp for counters used concurrently by game-loop workers.</summary>
        public static long BeginPerfCounter()
        {
            if (!_perfCountersEnabled) return 0;
            if (!_perfOutputStreamInitialized)
            {
                lock (_perfCountersLock)
                    if (_perfCountersEnabled && !_perfOutputStreamInitialized) InitializePerfSession();
            }
            if (!_perfCountersEnabled) return 0;
            long started = Stopwatch.GetTimestamp();
            PushCounterStart(started);
            return started;
        }

        // What this thread had allocated when each counter it is inside began, so a counter reports the
        // bytes allocated while it ran (Bots.Target, Bots.Path...), not only a whole tick step's.
        private const int CounterStackSize = 32;
        [ThreadStatic]
        private static long[] _counterStackStarted;
        [ThreadStatic]
        private static long[] _counterStackAllocated;
        [ThreadStatic]
        private static int _counterStackDepth;

        private static void PushCounterStart(long started)
        {
            long[] starts = _counterStackStarted ??= new long[CounterStackSize];
            long[] allocated = _counterStackAllocated ??= new long[CounterStackSize];
            // A counter begun and never ended (an exception without a finally) leaves its entry behind:
            // an outer counter ending clears it, and a full stack starts again.
            if (_counterStackDepth >= CounterStackSize)
                _counterStackDepth = 0;
            starts[_counterStackDepth] = started;
            allocated[_counterStackDepth++] = GC.GetAllocatedBytesForCurrentThread();
        }

        /// <summary>Bytes this thread allocated since the counter began, or -1 when its start is gone.</summary>
        private static long PopCounterAllocated(long started)
        {
            long[] starts = _counterStackStarted;
            if (starts == null)
                return -1;
            for (int i = _counterStackDepth - 1; i >= 0; i--)
            {
                if (starts[i] != started)
                    continue;
                _counterStackDepth = i;
                return Math.Max(GC.GetAllocatedBytesForCurrentThread() - _counterStackAllocated[i], 0);
            }
            return -1;
        }

        public static void EndPerfCounter(string uniqueID, long started)
        {
            if (started == 0 || !_perfCountersEnabled) return;
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            long allocatedBytes = PopCounterAllocated(started);

            // Every game-loop worker records here (bots alone tens of thousands of times a second). One
            // shared lock for each sample was the server's main lock contention while a perf session ran,
            // so each thread keeps its own pending samples and the report drains them.
            PendingCounterSamples pending = _threadPendingCounterSamples;
            if (pending == null)
            {
                pending = new();
                lock (_perfCountersLock)
                    _allPendingCounterSamples.Add(pending);
                _threadPendingCounterSamples = pending;
            }

            lock (pending.Lock)
                pending.Samples.Add((uniqueID, elapsed, started, allocatedBytes));
        }

        private sealed class PendingCounterSamples
        {
            public readonly Lock Lock = new();
            public readonly List<(string Id, double ElapsedMs, long Started, long AllocatedBytes)> Samples = new();
        }

        [ThreadStatic]
        private static PendingCounterSamples _threadPendingCounterSamples;
        private static readonly List<PendingCounterSamples> _allPendingCounterSamples = new();

        private static void DrainPendingCounterSamples()
        {
            lock (_perfCountersLock)
            {
                foreach (PendingCounterSamples pending in _allPendingCounterSamples)
                {
                    lock (pending.Lock)
                    {
                        foreach ((string id, double elapsedMs, long started, long allocatedBytes) in pending.Samples)
                        {
                            // A worker finishing after diagnostics stop/restart must not add its
                            // previous-session sample to the new report.
                            if (_perfCountersEnabled && started >= _perfSessionStartTimestamp)
                                RecordCounterMeasurement(id, elapsedMs, allocatedBytes);
                        }
                        pending.Samples.Clear();
                    }
                }
            }
        }

        public static long BeginGameEventMgrNotify()
        {
            if (!_gameEventMgrNotifyProfilingEnabled)
                return 0;

            return Stopwatch.GetTimestamp();
        }

        public static void EndGameEventMgrNotify(DOLEvent e, long startTimestamp)
        {
            if (!_gameEventMgrNotifyProfilingEnabled || startTimestamp == 0)
                return;

            double elapsedMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;

            lock (_gameEventMgrNotifyLock)
            {
                if (_gameEventMgrNotifyTimes.TryGetValue(e.Name, out List<double> eventTimeValues))
                    eventTimeValues.Add(elapsedMs);
                else
                {
                    eventTimeValues = [elapsedMs];
                    _gameEventMgrNotifyTimes[e.Name] = eventTimeValues;
                }
            }
        }

        public static void RequestPerfCounters(bool enable, long endTick = long.MaxValue)
        {
            _perfCountersStateRequest = enable ? StateChangeRequest.Start : StateChangeRequest.Stop;
            _perfCountersEndTick = endTick;
        }

        public static void RecordMonsterKilled()
        {
            if (!_perfCountersEnabled)
                return;

            Interlocked.Increment(ref _perfSessionMonstersKilled);
        }

        public static void RecordSpellCast()
        {
            if (!_perfCountersEnabled)
                return;

            Interlocked.Increment(ref _perfSessionSpellsCast);
        }

        public static void RecordApiRequest(string endpoint, double elapsedMs = 0, long responseBytes = -1)
        {
            if (!_perfCountersEnabled || string.IsNullOrWhiteSpace(endpoint))
                return;

            lock (_perfApiEndpointCountsLock)
            {
                if (!_perfApiEndpointStats.TryGetValue(endpoint, out ApiEndpointPerfStats stats))
                {
                    stats = new ApiEndpointPerfStats();
                    _perfApiEndpointStats[endpoint] = stats;
                }

                stats.Count++;
                stats.TotalElapsedMs += Math.Max(elapsedMs, 0);
                stats.MaxElapsedMs = Math.Max(stats.MaxElapsedMs, elapsedMs);
                if (responseBytes >= 0)
                {
                    stats.CountedResponses++;
                    stats.TotalResponseBytes += responseBytes;
                    stats.MaxResponseBytes = Math.Max(stats.MaxResponseBytes, responseBytes);
                }
            }
        }

        public static void RecordPostedAction(string serviceName, string actionName, double elapsedMs, double queueElapsedMs, bool isAsync)
        {
            if (!_perfCountersEnabled)
                return;

            _postedActionPerfCollector.Record(serviceName, actionName, elapsedMs, queueElapsedMs, isAsync);
        }

        public static void RecordLongOperation(string kind, string name, double elapsedMs, string context = null)
        {
            // /diag tick alone also feeds the slow tick history, which lists the long operations around a spike.
            if (_perfCountersEnabled || EnableTickProfiling)
                TickRecorder.NoteLongOperation(kind, name, elapsedMs, context);

            if (!_perfCountersEnabled)
                return;

            _longOperationPerfCollector.Record(kind, name, elapsedMs, context);
        }

        /// <summary>Writes one over-budget tick, with its per-step breakdown, to the perf report.</summary>
        internal static void WriteSlowTick(TickRecorder.TickSnapshot tick, IReadOnlyList<string> stepNames, List<TickRecorder.LongOperationNote> longOperations)
        {
            if (!_perfOutputStreamInitialized || _perfJsonWriter == null)
                return;

            try
            {
                _perfJsonWriter.WriteStartObject();
                _perfJsonWriter.WriteString("type", "slow_tick");
                _perfJsonWriter.WritePropertyName("tick");
                TickRecorder.WriteTick(_perfJsonWriter, tick, stepNames, true);
                _perfJsonWriter.WriteStartArray("longOperations");

                foreach (TickRecorder.LongOperationNote note in longOperations.Take(10))
                    TickRecorder.WriteLongOperation(_perfJsonWriter, note);

                _perfJsonWriter.WriteEndArray();
                _perfJsonWriter.WriteEndObject();
                _perfJsonWriter.Flush();
                _perfOutputStream.WriteByte((byte) '\n');
                _perfOutputStream.Flush();
            }
            finally
            {
                _perfJsonWriter.Reset(_perfOutputStream);
            }
        }

        public static void RequestServiceObjectCount()
        {
            _serviceObjectCountRequest = true;
        }

        public static void RequestGameEventMgrNotifyTimeReporting(bool enable, int intervalMilliseconds = 0)
        {
            if (enable)
            {
                _notifyProfilingIntervalRequest = intervalMilliseconds;
                _notifyProfilingStateRequest = StateChangeRequest.Start;
            }
            else
            {
                _notifyProfilingStateRequest = StateChangeRequest.Stop;
            }
        }

        private static void HandlePendingRequests()
        {
            // Perf counters state change.
            if (_perfCountersStateRequest is not StateChangeRequest.None)
            {
                if (_perfCountersStateRequest is StateChangeRequest.Start)
                {
                    if (!_perfCountersEnabled)
                        InitializePerfSession();

                    _perfCountersEnabled = true;
                }
                else
                {
                    if (_perfOutputStreamInitialized)
                    {
                        WritePerfSessionFooter();
                        _perfJsonWriter.Dispose();
                        _perfJsonWriter = null;
                        _perfOutputStream.Close();
                        _perfOutputStream = null;
                        _perfOutputStreamInitialized = false;
                    }

                    _perfCounters.Clear();
                    _perfCountersEnabled = false;
                }

                _perfCountersStateRequest = StateChangeRequest.None;
            }

            // GameEventMgr Notify profiling state change.
            if (_notifyProfilingStateRequest is not StateChangeRequest.None)
            {
                if (_notifyProfilingStateRequest is StateChangeRequest.Start)
                {
                    if (!_gameEventMgrNotifyProfilingEnabled)
                    {
                        _gameEventMgrNotifyProfilingEnabled = true;
                        _gameEventMgrNotifyTimerInterval = _notifyProfilingIntervalRequest;
                        _gameEventMgrNotifyTimerStartTick = MonotonicTime.NowMs;
                    }
                }
                else
                {
                    if (_gameEventMgrNotifyProfilingEnabled)
                    {
                        _gameEventMgrNotifyProfilingEnabled = false;
                        _gameEventMgrNotifyTimes.Clear();
                    }
                }

                _notifyProfilingStateRequest = StateChangeRequest.None;
            }

            // Service object count request.
            if (_serviceObjectCountRequest)
            {
                CheckServiceObjectCount = true;
                _serviceObjectCountRequest = false;
            }
        }

        private static void ReportPerfCounters()
        {
            if (!_perfCountersEnabled)
                return;

            lock (_perfCountersLock)
            {
                if (_perfCounters.Count > 0 && GameServiceUtils.ShouldTick(_perfNextSampleTick))
                {
                    _perfNextSampleTick = GameLoop.GameLoopTime + PerfSampleIntervalMs;

                    if (_perfLatestCounterSamples.Length != _perfCounters.Count)
                        _perfLatestCounterSamples = new LatestCounterJson[_perfCounters.Count];

                    int counterSampleIndex = 0;
                    foreach (var counter in _perfCounters)
                    {
                        _perfLatestCounterSamples[counterSampleIndex++] = new(
                            counter.Key,
                            Math.Round(counter.Value.Elapsed.TotalMilliseconds, 3));
                    }

                    DateTime nowUtc = DateTime.UtcNow;
                    TimeSpan currentCpuTime = _perfProcess.TotalProcessorTime;
                    double wallMsSinceLastSample = Math.Max((nowUtc - _perfSampleLastUtc).TotalMilliseconds, 1);
                    double cpuMsSinceLastSample = Math.Max((currentCpuTime - _perfSampleLastCpuTime).TotalMilliseconds, 0);
                    double cpuRatePercent = cpuMsSinceLastSample / (wallMsSinceLastSample * Math.Max(Environment.ProcessorCount, 1)) * 100;
                    _perfSampleLastUtc = nowUtc;
                    _perfSampleLastCpuTime = currentCpuTime;

                    double sessionElapsedMs = Math.Max((nowUtc - _perfSessionStartUtc).TotalMilliseconds, 1);
                    long allocatedBytes = GC.GetTotalAllocatedBytes(true);
                    long allocatedBytesSinceLastSample = Math.Max(allocatedBytes - _perfSampleLastAllocatedBytes, 0);
                    double allocatedBytesPerSecond = allocatedBytesSinceLastSample / wallMsSinceLastSample * 1000.0;
                    _perfSampleLastAllocatedBytes = allocatedBytes;

                    GCMemoryInfo gcMemoryInfo = GC.GetGCMemoryInfo();
                    long gcPauseDurationTicks = GC.GetTotalPauseDuration().Ticks;
                    int currentGcGen0Count = GC.CollectionCount(0);
                    int currentGcGen1Count = GC.CollectionCount(1);
                    int currentGcGen2Count = GC.CollectionCount(2);
                    double gcPauseMs = Math.Max((gcPauseDurationTicks - _perfSessionGcPauseDurationStartTicks) / (double)TimeSpan.TicksPerMillisecond, 0);
                    double gcPauseDeltaMs = Math.Max((gcPauseDurationTicks - _perfSampleLastGcPauseDurationTicks) / (double)TimeSpan.TicksPerMillisecond, 0);
                    double gcPausePercent = gcPauseMs / sessionElapsedMs * 100;
                    double gcPauseDeltaPercent = gcPauseDeltaMs / wallMsSinceLastSample * 100;
                    int gcGen0Count = Math.Max(currentGcGen0Count - _perfSessionGcGen0StartCount, 0);
                    int gcGen1Count = Math.Max(currentGcGen1Count - _perfSessionGcGen1StartCount, 0);
                    int gcGen2Count = Math.Max(currentGcGen2Count - _perfSessionGcGen2StartCount, 0);
                    int gcGen0Delta = Math.Max(currentGcGen0Count - _perfSampleLastGcGen0Count, 0);
                    int gcGen1Delta = Math.Max(currentGcGen1Count - _perfSampleLastGcGen1Count, 0);
                    int gcGen2Delta = Math.Max(currentGcGen2Count - _perfSampleLastGcGen2Count, 0);
                    _perfSampleLastGcPauseDurationTicks = gcPauseDurationTicks;
                    _perfSampleLastGcGen0Count = currentGcGen0Count;
                    _perfSampleLastGcGen1Count = currentGcGen1Count;
                    _perfSampleLastGcGen2Count = currentGcGen2Count;
                    long lockContentionCount = Math.Max(Monitor.LockContentionCount - _perfSessionLockContentionStartCount, 0);

                    int playersOnline = GetPlayersOnlineCount();
                    long monstersKilled = Volatile.Read(ref _perfSessionMonstersKilled);
                    long spellsCast = Volatile.Read(ref _perfSessionSpellsCast);
                    Dictionary<string, object> apiEndpointRequests = GetApiEndpointRequestStatsSnapshot();
                    PostedActionPerfReport postedActions = _postedActionPerfCollector.GetSampleAndReset();
                    LongOperationPerfReport longOperations = _longOperationPerfCollector.GetSampleAndReset();
                    PerfCounterSampleReport counterStats = GetCounterStatsSampleAndReset();
                    List<object> databaseOperations = GetDatabaseOperationDeltas();
                    double? tps = GetCurrentGameLoopTps();
                    object threadPool = GetThreadPoolSample(wallMsSinceLastSample);
                    object gcDetail = GetGcDetail(gcMemoryInfo);
                    List<object> loopAllocByStep = TickRecorder.GetSampleStepAllocationsAndReset()
                        .Take(15)
                        .Select(allocation => (object) new
                        {
                            step = allocation.Step,
                            bytes = allocation.Bytes,
                            bytesPerSec = Math.Round(allocation.Bytes / wallMsSinceLastSample * 1000.0, 0)
                        })
                        .ToList();
                    WritePerfJsonRecord(new
                    {
                        type = "sample",
                        utc = nowUtc,
                        targetTps = GetTargetTps(),
                        tickBudgetMs = Math.Round(GameLoop.TickDuration, 3),
                        playersOnline,
                        monstersKilled,
                        spellsCast,
                        tps,
                        health = GetPerfHealth(counterStats),
                        tickWindow = counterStats.tickWindow,
                        countersByTotalMs = counterStats.topByTotalMs,
                        countersByMaxMs = counterStats.topByMaxMs,
                        counters = counterStats.counters,
                        cpuRatePct = Math.Round(cpuRatePercent, 3),
                        allocatedBytesPerSec = Math.Round(allocatedBytesPerSecond, 0),
                        allocatedBytesDelta = allocatedBytesSinceLastSample,
                        loopAllocByStep,
                        totalAllocatedBytes = allocatedBytes,
                        gcHeapSizeBytes = gcMemoryInfo.HeapSizeBytes,
                        gcFragmentedBytes = gcMemoryInfo.FragmentedBytes,
                        gcDetail,
                        gcPausePct = Math.Round(gcPausePercent, 4),
                        gcPauseDeltaMs = Math.Round(gcPauseDeltaMs, 3),
                        gcPauseDeltaPct = Math.Round(gcPauseDeltaPercent, 4),
                        gcCount = new
                        {
                            gen0 = gcGen0Count,
                            gen1 = gcGen1Count,
                            gen2 = gcGen2Count
                        },
                        gcCountDelta = new
                        {
                            gen0 = gcGen0Delta,
                            gen1 = gcGen1Delta,
                            gen2 = gcGen2Delta
                        },
                        monitorLockContention = lockContentionCount,
                        threadPool,
                        botWritesPending = BotWrites.Pending,
                        botWritesLatestPending = BotWrites.LatestPending,
                        databaseOperations,
                        apiEndpointRequests,
                        postedActions,
                        longOperations,
                        latestCounters = _perfLatestCounterSamples
                    });
                }

                if (GameServiceUtils.ShouldTick(_perfCountersEndTick))
                    _perfCountersStateRequest = StateChangeRequest.Stop;
            }
        }

        private static void ReportGameEventMgrNotifyTimes()
        {
            if (!_gameEventMgrNotifyProfilingEnabled || MonotonicTime.NowMs - _gameEventMgrNotifyTimerStartTick <= _gameEventMgrNotifyTimerInterval)
                return;

            ReadOnlySpan<char> actualInterval = TruncateString((MonotonicTime.NowMs - _gameEventMgrNotifyTimerStartTick).ToString(), 5);
            log.Debug($"==== GameEventMgr Notify() Costs (Requested Interval: {_gameEventMgrNotifyTimerInterval}ms | Actual Interval: {actualInterval}ms) ====");

            lock (_gameEventMgrNotifyLock)
            {
                foreach (var NotifyData in _gameEventMgrNotifyTimes)
                {
                    List<double> EventTimeValues = NotifyData.Value;
                    string EventNameString = NotifyData.Key.PadRight(30);
                    double TotalCost = 0;
                    double MinCost = double.MaxValue;
                    double MaxCost = 0;

                    foreach (double time in EventTimeValues)
                    {
                        TotalCost += time;

                        if (time < MinCost)
                            MinCost = time;

                        if (time > MaxCost)
                            MaxCost = time;
                    }

                    int NumValues = EventTimeValues.Count;
                    double AvgCost = TotalCost / NumValues;
                    string NumValuesString = NumValues.ToString().PadRight(4);
                    ReadOnlySpan<char> TotalCostString = TruncateString(TotalCost.ToString(), 5);
                    ReadOnlySpan<char> MinCostString = TruncateString(MinCost.ToString(), 5);
                    ReadOnlySpan<char> MaxCostString = TruncateString(MaxCost.ToString(), 5);
                    ReadOnlySpan<char> AvgCostString = TruncateString(AvgCost.ToString(), 5);
                    log.Debug($"{EventNameString} - # Calls: {NumValuesString} | Total: {TotalCostString}ms | Avg: {AvgCostString}ms | Min: {MinCostString}ms | Max: {MaxCostString}ms");
                }

                _gameEventMgrNotifyTimes.Clear();
                _gameEventMgrNotifyTimerStartTick = MonotonicTime.NowMs;
                log.Debug("---------------------------------------------------------------------------");
            }
        }

        private enum StateChangeRequest
        {
            None,
            Start,
            Stop
        }

        private static void InitializePerfSession()
        {
            _perfSessionStartTimestamp = Stopwatch.GetTimestamp();
            _perfSessionStartUtc = DateTime.UtcNow;
            _perfSessionPlayersOnlineAtStart = GetPlayersOnlineCount();
            Interlocked.Exchange(ref _perfSessionMonstersKilled, 0);
            Interlocked.Exchange(ref _perfSessionSpellsCast, 0);
            _perfSessionGcPauseDurationStartTicks = GC.GetTotalPauseDuration().Ticks;
            _perfSessionGcGen0StartCount = GC.CollectionCount(0);
            _perfSessionGcGen1StartCount = GC.CollectionCount(1);
            _perfSessionGcGen2StartCount = GC.CollectionCount(2);
            _perfSampleLastGcPauseDurationTicks = _perfSessionGcPauseDurationStartTicks;
            _perfSampleLastGcGen0Count = _perfSessionGcGen0StartCount;
            _perfSampleLastGcGen1Count = _perfSessionGcGen1StartCount;
            _perfSampleLastGcGen2Count = _perfSessionGcGen2StartCount;
            _perfSessionLockContentionStartCount = Monitor.LockContentionCount;
            _perfNextSampleTick = 0;
            _perfSampleCounterStats.Clear();
            _perfSessionCounterStats.Clear();
            lock (_perfApiEndpointCountsLock)
                _perfApiEndpointStats.Clear();
            _postedActionPerfCollector.Reset();
            _longOperationPerfCollector.Reset();
            TickRecorder.ResetPerfSession();

            _perfProcess ??= Process.GetCurrentProcess();
            Process process = _perfProcess;
            _perfSampleLastUtc = _perfSessionStartUtc;
            _perfSampleLastCpuTime = process.TotalProcessorTime;
            // Perf diagnostics are explicitly enabled and sampled only once per second. Use the
            // precise counter here because the approximate .NET 10 counter can remain stale for
            // the entire capture, producing a false zero allocation rate.
            _perfSampleLastAllocatedBytes = GC.GetTotalAllocatedBytes(true);
            _perfSampleLastThreadPoolCompleted = ThreadPool.CompletedWorkItemCount;
            _perfSampleLastDatabaseSnapshots = GetDatabaseSnapshotsByKey();

            string filePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"Perf_{DateTime.Now.ToFileTime()}.jsonl");
            _perfOutputStream = new FileStream(filePath, new FileStreamOptions
            {
                Mode = FileMode.Create,
                Access = FileAccess.Write,
                Share = FileShare.Read,
                BufferSize = 64 * 1024,
                Options = FileOptions.SequentialScan
            });
            _perfJsonWriter = new Utf8JsonWriter(_perfOutputStream);
            _perfOutputStreamInitialized = true;

            WritePerfJsonRecord(new
            {
                type = "session_start",
                utcStart = _perfSessionStartUtc,
                feature_echoes = EchoService.Instance.IsEnabled,
                build = BuildVersion,
                machineName = Environment.MachineName,
                playersOnlineAtStart = _perfSessionPlayersOnlineAtStart,
                processId = process.Id,
                processName = process.ProcessName,
                environmentProcessorCount = Environment.ProcessorCount,
                serverGc = System.Runtime.GCSettings.IsServerGC,
                // HeapCount and the DATAS mode: DATAS (the .NET 9+ default for Server GC) shrinks the heap count
                // and the gen0 budget, which shows up as frequent ~30 ms gen0 pauses on a big heap.
                gcConfig = GC.GetConfigurationVariables(),
                allocationCounterMode = "precise",
                countersTracked = new[]
                {
                    "monstersKilled",
                    "spellsCast",
                    "tps",
                    "gcPausePct",
                    "gcPauseDeltaMs",
                    "gcPauseDeltaPct",
                    "gcCount",
                    "gcCountDelta",
                    "gcHeapSizeBytes",
                    "allocatedBytesPerSec",
                    "allocatedBytesDelta",
                    "loopAllocByStep",
                    "slow_tick",
                    "cpuRatePct",
                    "monitorLockContention",
                    "threadPool",
                    "gcDetail",
                    "counterAllocatedBytes",
                    "apiReplyBytes",
                    "databaseOperations",
                    "apiEndpointRequests",
                    "postedActions",
                    "longOperations",
                    "tickWindow",
                    "countersByTotalMs",
                    "countersByMaxMs"
                }
            });
        }

        private static void WritePerfSessionFooter()
        {
            DateTime nowUtc = DateTime.UtcNow;
            TimeSpan duration = nowUtc - _perfSessionStartUtc;
            int playersOnlineNow = GetPlayersOnlineCount();
            long monstersKilled = Volatile.Read(ref _perfSessionMonstersKilled);
            long spellsCast = Volatile.Read(ref _perfSessionSpellsCast);
            double gcPauseMs = Math.Max((GC.GetTotalPauseDuration().Ticks - _perfSessionGcPauseDurationStartTicks) / (double)TimeSpan.TicksPerMillisecond, 0);
            double gcPausePercent = gcPauseMs / Math.Max(duration.TotalMilliseconds, 1) * 100;
            int gcGen0Count = Math.Max(GC.CollectionCount(0) - _perfSessionGcGen0StartCount, 0);
            int gcGen1Count = Math.Max(GC.CollectionCount(1) - _perfSessionGcGen1StartCount, 0);
            int gcGen2Count = Math.Max(GC.CollectionCount(2) - _perfSessionGcGen2StartCount, 0);
            long lockContentionCount = Math.Max(Monitor.LockContentionCount - _perfSessionLockContentionStartCount, 0);
            Dictionary<string, object> apiEndpointRequests = GetApiEndpointRequestStatsSnapshot();
            PostedActionPerfReport postedActionsSummary = _postedActionPerfCollector.GetSessionSummary();
            LongOperationPerfReport longOperationsSummary = _longOperationPerfCollector.GetSessionSummary();
            PerfCounterSampleReport counterStatsSummary = GetCounterStatsSessionSummary();
            double? tps = GetCurrentGameLoopTps();

            WritePerfJsonRecord(new
            {
                type = "session_summary",
                utcEnd = nowUtc,
                durationSeconds = Math.Round(duration.TotalSeconds, 3),
                playersOnlineAtStart = _perfSessionPlayersOnlineAtStart,
                playersOnlineAtEnd = playersOnlineNow,
                monstersKilled,
                spellsCast,
                tps,
                targetTps = GetTargetTps(),
                tickBudgetMs = Math.Round(GameLoop.TickDuration, 3),
                health = GetPerfHealth(counterStatsSummary),
                tickWindow = counterStatsSummary.tickWindow,
                countersByTotalMs = counterStatsSummary.topByTotalMs,
                countersByMaxMs = counterStatsSummary.topByMaxMs,
                gcPausePct = Math.Round(gcPausePercent, 4),
                gcCount = new
                {
                    gen0 = gcGen0Count,
                    gen1 = gcGen1Count,
                    gen2 = gcGen2Count
                },
                monitorLockContention = lockContentionCount,
                    botWritesPending = BotWrites.Pending,
                    botWritesLatestPending = BotWrites.LatestPending,
                apiEndpointRequests,
                postedActionsSummary,
                longOperationsSummary,
                loopAllocByStep = TickRecorder.GetSessionStepAllocations()
                    .Select(static allocation => new { step = allocation.Step, bytes = allocation.Bytes })
                    .ToList()
            });
        }

        private static object GetThreadPoolSample(double wallMsSinceLastSample)
        {
            long completed = ThreadPool.CompletedWorkItemCount;
            long completedDelta = Math.Max(completed - _perfSampleLastThreadPoolCompleted, 0);
            _perfSampleLastThreadPoolCompleted = completed;

            // The last probe's wait, or, while it still waits, how long it has waited so far.
            long queuedAt = Interlocked.Read(ref _threadPoolProbeQueuedAt);
            double probeDelayMs = queuedAt != 0 ? Stopwatch.GetElapsedTime(queuedAt).TotalMilliseconds : Volatile.Read(ref _threadPoolProbeDelayMs);
            if (queuedAt == 0)
            {
                Interlocked.Exchange(ref _threadPoolProbeQueuedAt, Stopwatch.GetTimestamp());
                ThreadPool.UnsafeQueueUserWorkItem<object>(static _ =>
                {
                    long started = Interlocked.Exchange(ref _threadPoolProbeQueuedAt, 0);
                    if (started != 0)
                        Volatile.Write(ref _threadPoolProbeDelayMs, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                }, null, preferLocal: false);
            }

            ThreadPool.GetMinThreads(out int minWorkers, out int minIo);
            return new
            {
                threads = ThreadPool.ThreadCount,
                minWorkerThreads = minWorkers,
                minIoThreads = minIo,
                queuedWorkItems = ThreadPool.PendingWorkItemCount,
                completedPerSec = Math.Round(completedDelta / wallMsSinceLastSample * 1000.0, 0),
                queueDelayMs = Math.Round(probeDelayMs, 3)
            };
        }

        /// <summary>
        /// What the last collections did: promoted bytes and pinned objects explain long gen0/gen1 pauses
        /// on a big heap, and each generation's size and fragmentation where the heap is.
        /// </summary>
        private static object GetGcDetail(GCMemoryInfo any)
        {
            static object Collection(GCMemoryInfo info) => info.Index == 0 ? null : new
            {
                index = info.Index,
                generation = info.Generation,
                compacted = info.Compacted,
                concurrent = info.Concurrent,
                promotedBytes = info.PromotedBytes,
                pinnedObjects = info.PinnedObjectsCount,
                pauseMs = Math.Round(info.PauseDurations.Length == 0 ? 0 : (info.PauseDurations[0] + (info.PauseDurations.Length > 1 ? info.PauseDurations[1] : TimeSpan.Zero)).TotalMilliseconds, 3),
                finalizationPending = info.FinalizationPendingCount
            };

            ReadOnlySpan<GCGenerationInfo> generations = any.GenerationInfo;
            string[] names = ["gen0", "gen1", "gen2", "loh", "poh"];
            List<object> heap = new(generations.Length);
            for (int i = 0; i < generations.Length && i < names.Length; i++)
                heap.Add(new { gen = names[i], sizeAfterBytes = generations[i].SizeAfterBytes, fragmentedAfterBytes = generations[i].FragmentationAfterBytes });

            return new
            {
                last = Collection(any),
                lastEphemeral = Collection(GC.GetGCMemoryInfo(GCKind.Ephemeral)),
                lastFullBlocking = Collection(GC.GetGCMemoryInfo(GCKind.FullBlocking)),
                lastBackground = Collection(GC.GetGCMemoryInfo(GCKind.Background)),
                heap,
                committedBytes = any.TotalCommittedBytes,
                memoryLoadBytes = any.MemoryLoadBytes,
                highMemoryLoadThresholdBytes = any.HighMemoryLoadThresholdBytes,
                heapCount = GC.GetConfigurationVariables().TryGetValue("HeapCount", out object heapCount) ? heapCount : null
            };
        }

        private static void RecordCounterMeasurement(string id, double elapsedMs, long allocatedBytes = -1)
        {
            elapsedMs = Math.Max(elapsedMs, 0);
            RecordCounterMeasurement(_perfSampleCounterStats, id, elapsedMs, allocatedBytes);
            RecordCounterMeasurement(_perfSessionCounterStats, id, elapsedMs, allocatedBytes);
        }

        private static void RecordCounterMeasurement(Dictionary<string, RollingPerfStats> statsById, string id, double elapsedMs, long allocatedBytes)
        {
            if (!statsById.TryGetValue(id, out RollingPerfStats stats))
            {
                stats = new RollingPerfStats(id);
                statsById[id] = stats;
            }

            stats.Record(elapsedMs, allocatedBytes);
        }

        private static PerfCounterSampleReport GetCounterStatsSampleAndReset()
        {
            DrainPendingCounterSamples();
            PerfCounterSampleReport report = CreateCounterStatsReport(_perfSampleCounterStats.Values);

            // Reused rather than cleared: each holds a histogram, and counters mostly recur every sample.
            foreach (RollingPerfStats stats in _perfSampleCounterStats.Values)
                stats.Reset();

            return report;
        }

        private static PerfCounterSampleReport GetCounterStatsSessionSummary()
        {
            lock (_perfCountersLock)
            {
                DrainPendingCounterSamples();
                return CreateCounterStatsReport(_perfSessionCounterStats.Values);
            }
        }

        private static PerfCounterSampleReport CreateCounterStatsReport(IEnumerable<RollingPerfStats> stats)
        {
            List<RollingPerfStats> snapshot = stats.ToList();
            List<CounterJson> counters = new(snapshot.Count);
            CounterJson gameLoopCounter = null;

            foreach (RollingPerfStats stat in snapshot)
            {
                if (stat.Count == 0)
                    continue;

                CounterJson counter = stat.ToJsonObject();
                counters.Add(counter);

                if (string.Equals(stat.Id, GameLoop.THREAD_NAME, StringComparison.OrdinalIgnoreCase))
                    gameLoopCounter = counter;
            }

            counters.Sort(static (left, right) => right.totalMs.CompareTo(left.totalMs));
            int topCount = Math.Min(20, counters.Count);
            TickWindowJson tickWindow = gameLoopCounter == null ? null : new()
            {
                ticks = gameLoopCounter.count,
                avgMs = gameLoopCounter.avgMs,
                maxMs = gameLoopCounter.maxMs,
                p95Ms = gameLoopCounter.p95Ms,
                p99Ms = gameLoopCounter.p99Ms,
                overBudgetTicks = gameLoopCounter.overBudgetCount
            };

            return new PerfCounterSampleReport
            {
                tickWindow = tickWindow,
                counters = counters,
                topByTotalMs = counters.GetRange(0, topCount),
                topByMaxMs = counters
                    .OrderByDescending(static counter => counter.maxMs)
                    .Take(topCount)
                    .ToList()
            };
        }

        private static double GetTargetTps()
        {
            return GameLoop.TickDuration <= 0 ? 0 : Math.Round(1000.0 / GameLoop.TickDuration, 3);
        }

        private static string GetPerfHealth(PerfCounterSampleReport report)
        {
            if (report?.tickWindow is not TickWindowJson tickWindow || tickWindow.ticks <= 0)
                return "unknown";

            double overBudgetRatio = tickWindow.overBudgetTicks / (double) tickWindow.ticks;

            if (tickWindow.maxMs >= GameLoop.TickDuration * 4 || overBudgetRatio >= 0.25)
                return "critical";

            if (tickWindow.maxMs >= GameLoop.TickDuration * 2 || overBudgetRatio >= 0.05)
                return "warning";

            return "ok";
        }

        private static List<object> GetDatabaseOperationDeltas()
        {
            Dictionary<DatabaseDiagnosticKey, DatabaseDiagnosticSnapshot> currentSnapshots = GetDatabaseSnapshotsByKey();
            List<DatabaseOperationDelta> deltas = new();

            foreach (KeyValuePair<DatabaseDiagnosticKey, DatabaseDiagnosticSnapshot> entry in currentSnapshots)
            {
                _perfSampleLastDatabaseSnapshots.TryGetValue(entry.Key, out DatabaseDiagnosticSnapshot previous);
                DatabaseDiagnosticSnapshot current = entry.Value;
                long countDelta = Math.Max(current.Count - (previous?.Count ?? 0), 0);

                if (countDelta == 0)
                    continue;

                long rowsDelta = Math.Max(current.Rows - (previous?.Rows ?? 0), 0);
                long totalElapsedMsDelta = Math.Max(current.TotalElapsedMs - (previous?.TotalElapsedMs ?? 0), 0);

                deltas.Add(new()
                {
                    table = current.TableName,
                    operation = current.Operation,
                    count = countDelta,
                    rows = rowsDelta,
                    totalMs = totalElapsedMsDelta,
                    avgMs = Math.Round(totalElapsedMsDelta / (double) countDelta, 3),
                    cumulativeMaxMs = current.MaxElapsedMs
                });
            }

            _perfSampleLastDatabaseSnapshots = currentSnapshots;

            return deltas
                .OrderByDescending(static delta => delta.totalMs)
                .Take(20)
                .Cast<object>()
                .ToList();
        }

        private static Dictionary<DatabaseDiagnosticKey, DatabaseDiagnosticSnapshot> GetDatabaseSnapshotsByKey()
        {
            return DatabaseDiagnostics.GetSnapshots()
                .ToDictionary(
                    static snapshot => new DatabaseDiagnosticKey(snapshot.TableName, snapshot.Operation),
                    static snapshot => snapshot);
        }

        private static double? GetCurrentGameLoopTps()
        {
            List<(int intervalMs, double averageTps)> averageTps = GameLoop.GetAverageTps();

            if (averageTps.Count == 0)
                return null;

            return Math.Round(averageTps[0].averageTps, 3);
        }

        private static Dictionary<string, object> GetApiEndpointRequestStatsSnapshot()
        {
            lock (_perfApiEndpointCountsLock)
            {
                Dictionary<string, object> snapshot = new(_perfApiEndpointStats.Count, StringComparer.OrdinalIgnoreCase);

                foreach (KeyValuePair<string, ApiEndpointPerfStats> entry in _perfApiEndpointStats)
                {
                    long count = Math.Max(entry.Value.Count, 0);
                    double averageMs = count == 0 ? 0 : entry.Value.TotalElapsedMs / count;
                    ApiEndpointPerfStats stats = entry.Value;
                    snapshot[entry.Key] = new
                    {
                        count,
                        averageMs = Math.Round(averageMs, 3),
                        maxMs = Math.Round(stats.MaxElapsedMs, 3),
                        // Reply sizes: big replies are allocation (serialising) here and parsing for bots.
                        totalBytes = stats.TotalResponseBytes,
                        averageBytes = stats.CountedResponses == 0 ? 0 : stats.TotalResponseBytes / stats.CountedResponses,
                        maxBytes = stats.MaxResponseBytes
                    };
                }

                return snapshot;
            }
        }

        private sealed class ApiEndpointPerfStats
        {
            public long Count { get; set; }
            public double TotalElapsedMs { get; set; }
            public double MaxElapsedMs { get; set; }
            public long CountedResponses { get; set; }
            public long TotalResponseBytes { get; set; }
            public long MaxResponseBytes { get; set; }
        }

        private readonly record struct DatabaseDiagnosticKey(string TableName, string Operation);
        private readonly record struct LatestCounterJson(string id, double elapsedMs);

        private sealed class PerfCounterSampleReport
        {
            public TickWindowJson tickWindow { get; set; }
            public List<CounterJson> counters { get; set; } = [];
            public List<CounterJson> topByTotalMs { get; set; } = [];
            public List<CounterJson> topByMaxMs { get; set; } = [];
        }

        private sealed class RollingPerfStats
        {
            // Every value counts towards the percentiles. A list capped at 10000 values made session
            // p95/p99 describe only the first minutes of a capture (seconds, for per-bot counters).
            private readonly PerfHistogram _histogram = new();

            public string Id { get; }
            public long Count => _histogram.Count;
            public long OverBudgetCount { get; private set; }
            public double TotalMs { get; private set; }
            public double MaxMs => _histogram.MaxMs;
            /// <summary>Allocated by the thread that timed each call; null for counters timed without it.</summary>
            public long? AllocatedBytes { get; private set; }

            public RollingPerfStats(string id)
            {
                Id = id;
            }

            public void Record(double elapsedMs, long allocatedBytes = -1)
            {
                TotalMs += elapsedMs;
                if (allocatedBytes >= 0)
                    AllocatedBytes = (AllocatedBytes ?? 0) + allocatedBytes;
                _histogram.Record(elapsedMs);

                if (GameLoop.TickDuration > 0 && elapsedMs > GameLoop.TickDuration)
                    OverBudgetCount++;
            }

            public void Reset()
            {
                _histogram.Reset();
                OverBudgetCount = 0;
                TotalMs = 0;
                AllocatedBytes = null;
            }

            public CounterJson ToJsonObject()
            {
                return new()
                {
                    id = Id,
                    count = Count,
                    totalMs = Math.Round(TotalMs, 3),
                    avgMs = Count == 0 ? 0 : Math.Round(TotalMs / Count, 3),
                    maxMs = Math.Round(MaxMs, 3),
                    p95Ms = Math.Round(_histogram.GetPercentile(0.95), 3),
                    p99Ms = Math.Round(_histogram.GetPercentile(0.99), 3),
                    overBudgetCount = OverBudgetCount,
                    allocatedBytes = AllocatedBytes
                };
            }
        }

        private sealed class CounterJson
        {
            public string id { get; init; }
            public long count { get; init; }
            public double totalMs { get; init; }
            public double avgMs { get; init; }
            public double maxMs { get; init; }
            public double p95Ms { get; init; }
            public double p99Ms { get; init; }
            public long overBudgetCount { get; init; }
            /// <summary>
            /// Bytes allocated on the thread that timed the counter. A counter around parallel work
            /// (BotService, Bots.Brain) misses its workers' allocation: see loopAllocByStep and Bots.Party.
            /// </summary>
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public long? allocatedBytes { get; init; }
        }

        private sealed class TickWindowJson
        {
            public long ticks { get; init; }
            public double avgMs { get; init; }
            public double maxMs { get; init; }
            public double p95Ms { get; init; }
            public double p99Ms { get; init; }
            public long overBudgetTicks { get; init; }
        }

        private sealed class DatabaseOperationDelta
        {
            public string table { get; init; }
            public string operation { get; init; }
            public long count { get; init; }
            public long rows { get; init; }
            public long totalMs { get; init; }
            public double avgMs { get; init; }
            public long cumulativeMaxMs { get; init; }
        }

        private sealed class LongOperationPerfCollector
        {
            private const int TopOperationCount = 20;
            private readonly Lock _lock = new();
            private readonly Dictionary<string, LongOperationPerfStats> _sampleStats = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, LongOperationPerfStats> _sessionStats = new(StringComparer.OrdinalIgnoreCase);

            public void Record(string kind, string name, double elapsedMs, string context)
            {
                kind = string.IsNullOrWhiteSpace(kind) ? "<unknown>" : kind;
                name = string.IsNullOrWhiteSpace(name) ? "<unknown>" : name;
                context = string.IsNullOrWhiteSpace(context) ? null : context;
                elapsedMs = Math.Max(elapsedMs, 0);
                // The context identifies a caller instance (often a player/session). It is
                // useful for the slowest sample, but must not define the aggregation key:
                // otherwise a long-running diagnostic session retains one entry per caller.
                string key = kind + "\n" + name;

                lock (_lock)
                {
                    Record(_sampleStats, key, kind, name, elapsedMs, context);
                    Record(_sessionStats, key, kind, name, elapsedMs, context);
                }
            }

            public LongOperationPerfReport GetSampleAndReset()
            {
                lock (_lock)
                {
                    LongOperationPerfReport report = CreateReport(_sampleStats.Values);
                    _sampleStats.Clear();
                    return report;
                }
            }

            public LongOperationPerfReport GetSessionSummary()
            {
                lock (_lock)
                    return CreateReport(_sessionStats.Values);
            }

            public void Reset()
            {
                lock (_lock)
                {
                    _sampleStats.Clear();
                    _sessionStats.Clear();
                }
            }

            private static void Record(
                Dictionary<string, LongOperationPerfStats> statsByKey,
                string key,
                string kind,
                string name,
                double elapsedMs,
                string context)
            {
                if (!statsByKey.TryGetValue(key, out LongOperationPerfStats stats))
                {
                    stats = new LongOperationPerfStats(kind, name, context);
                    statsByKey[key] = stats;
                }

                stats.Count++;
                stats.TotalMs += elapsedMs;
                if (elapsedMs >= stats.MaxMs)
                {
                    stats.MaxMs = elapsedMs;
                    stats.Context = context;
                }
            }

            private static LongOperationPerfReport CreateReport(IEnumerable<LongOperationPerfStats> stats)
            {
                List<LongOperationPerfStats> snapshot = stats.ToList();
                long totalCount = snapshot.Sum(static stat => stat.Count);
                List<LongOperationJson> operations = snapshot
                    .Select(static stat => stat.ToJsonObject())
                    .ToList();

                return new()
                {
                    totalCount = totalCount,
                    topByTotalMs = operations
                        .OrderByDescending(static operation => operation.totalMs)
                        .Take(TopOperationCount)
                        .ToList(),
                    topByMaxMs = operations
                        .OrderByDescending(static operation => operation.maxMs)
                        .Take(TopOperationCount)
                        .ToList()
                };
            }
        }

        private sealed class LongOperationPerfStats
        {
            public readonly string Kind;
            public readonly string Name;
            public string Context;
            public long Count;
            public double TotalMs;
            public double MaxMs;

            public LongOperationPerfStats(string kind, string name, string context)
            {
                Kind = kind;
                Name = name;
                Context = context;
            }

            public LongOperationJson ToJsonObject()
            {
                return new()
                {
                    kind = Kind,
                    name = Name,
                    context = Context,
                    count = Count,
                    totalMs = Math.Round(TotalMs, 3),
                    avgMs = Count == 0 ? 0 : Math.Round(TotalMs / Count, 3),
                    maxMs = Math.Round(MaxMs, 3)
                };
            }
        }

        private sealed class LongOperationPerfReport
        {
            public long totalCount { get; set; }
            public List<LongOperationJson> topByTotalMs { get; set; } = [];
            public List<LongOperationJson> topByMaxMs { get; set; } = [];
        }

        private sealed class LongOperationJson
        {
            public string kind { get; init; }
            public string name { get; init; }
            public string context { get; init; }
            public long count { get; init; }
            public double totalMs { get; init; }
            public double avgMs { get; init; }
            public double maxMs { get; init; }
        }

        private sealed class PostedActionPerfCollector
        {
            private const int TopActionCount = 20;
            private readonly Lock _lock = new();
            private readonly Dictionary<string, PostedActionPerfStats> _sampleStats = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, PostedActionPerfStats> _sessionStats = new(StringComparer.OrdinalIgnoreCase);

            public void Record(string serviceName, string actionName, double elapsedMs, double queueElapsedMs, bool isAsync)
            {
                serviceName = string.IsNullOrWhiteSpace(serviceName) ? "<unknown>" : serviceName;
                actionName = string.IsNullOrWhiteSpace(actionName) ? "<unknown>" : actionName;
                elapsedMs = Math.Max(elapsedMs, 0);
                queueElapsedMs = Math.Max(queueElapsedMs, 0);
                string key = serviceName + "\n" + actionName;

                lock (_lock)
                {
                    Record(_sampleStats, key, serviceName, actionName, elapsedMs, queueElapsedMs, isAsync);
                    Record(_sessionStats, key, serviceName, actionName, elapsedMs, queueElapsedMs, isAsync);
                }
            }

            public PostedActionPerfReport GetSampleAndReset()
            {
                lock (_lock)
                {
                    PostedActionPerfReport report = CreateReport(_sampleStats.Values);
                    _sampleStats.Clear();
                    return report;
                }
            }

            public PostedActionPerfReport GetSessionSummary()
            {
                lock (_lock)
                    return CreateReport(_sessionStats.Values);
            }

            public void Reset()
            {
                lock (_lock)
                {
                    _sampleStats.Clear();
                    _sessionStats.Clear();
                }
            }

            private static void Record(
                Dictionary<string, PostedActionPerfStats> statsByKey,
                string key,
                string serviceName,
                string actionName,
                double elapsedMs,
                double queueElapsedMs,
                bool isAsync)
            {
                if (!statsByKey.TryGetValue(key, out PostedActionPerfStats stats))
                {
                    stats = new PostedActionPerfStats(serviceName, actionName);
                    statsByKey[key] = stats;
                }

                stats.Count++;
                stats.TotalMs += elapsedMs;
                stats.MaxMs = Math.Max(stats.MaxMs, elapsedMs);
                stats.TotalQueueMs += queueElapsedMs;
                stats.MaxQueueMs = Math.Max(stats.MaxQueueMs, queueElapsedMs);

                if (isAsync)
                    stats.AsyncCount++;
            }

            private static PostedActionPerfReport CreateReport(IEnumerable<PostedActionPerfStats> stats)
            {
                List<PostedActionPerfStats> snapshot = stats.ToList();
                long totalCount = snapshot.Sum(static stat => stat.Count);
                double totalElapsedMs = snapshot.Sum(static stat => stat.TotalMs);
                List<PostedActionJson> actions = snapshot
                    .Select(static stat => stat.ToJsonObject())
                    .OrderByDescending(static action => action.totalMs)
                    .ToList();

                return new PostedActionPerfReport
                {
                    totalCount = totalCount,
                    totalElapsedMs = Math.Round(totalElapsedMs, 3),
                    actions = actions,
                    topByTotalMs = actions.Take(TopActionCount).ToList(),
                    topByMaxMs = actions
                        .OrderByDescending(static action => action.maxMs)
                        .Take(TopActionCount)
                        .ToList()
                };
            }
        }

        private sealed class PostedActionPerfStats
        {
            public readonly string Service;
            public readonly string Name;
            public long Count;
            public long AsyncCount;
            public double TotalMs;
            public double MaxMs;
            public double TotalQueueMs;
            public double MaxQueueMs;

            public PostedActionPerfStats(string service, string name)
            {
                Service = service;
                Name = name;
            }

            public PostedActionJson ToJsonObject()
            {
                return new()
                {
                    service = Service,
                    name = Name,
                    count = Count,
                    asyncCount = AsyncCount,
                    asyncDelegateCount = AsyncCount,
                    totalMs = Math.Round(TotalMs, 3),
                    avgMs = Count == 0 ? 0 : Math.Round(TotalMs / Count, 3),
                    maxMs = Math.Round(MaxMs, 3),
                    queueAvgMs = Count == 0 ? 0 : Math.Round(TotalQueueMs / Count, 3),
                    queueMaxMs = Math.Round(MaxQueueMs, 3)
                };
            }
        }

        private sealed class PostedActionPerfReport
        {
            public long totalCount { get; set; }
            public double totalElapsedMs { get; set; }
            public List<PostedActionJson> actions { get; set; } = [];
            public List<PostedActionJson> topByTotalMs { get; set; } = [];
            public List<PostedActionJson> topByMaxMs { get; set; } = [];
        }

        private sealed class PostedActionJson
        {
            public string service { get; init; }
            public string name { get; init; }
            public long count { get; init; }
            public long asyncCount { get; init; }
            public long asyncDelegateCount { get; init; }
            public double totalMs { get; init; }
            public double avgMs { get; init; }
            public double maxMs { get; init; }
            public double queueAvgMs { get; init; }
            public double queueMaxMs { get; init; }
        }

        private static void WritePerfJsonRecord(object record)
        {
            JsonSerializer.Serialize(_perfJsonWriter, record, record.GetType(), _perfJsonSerializerOptions);
            _perfJsonWriter.Flush();
            _perfOutputStream.WriteByte((byte) '\n');
            _perfOutputStream.Flush();
            _perfJsonWriter.Reset(_perfOutputStream);
        }

        private static int GetPlayersOnlineCount()
        {
            return ClientService.Instance?.GetPlayers().Count ?? 0;
        }

        private static ReadOnlySpan<char> TruncateString(string str, int maxLength)
        {
            ReadOnlySpan<char> span = str;

            if (span.Length > maxLength)
                span = span[..maxLength];

            return span;
        }
    }
}

namespace DOL.GS.Commands
{
    [Cmd(
    "&diag",
    ePrivLevel.GM,
    "Toggle server logging of performance diagnostics.",
    "/diag perf <on|off> [duration] to toggle performance diagnostics logging on server with an optional duration (in minutes).",
    "/diag notify <on|off> <interval> to toggle GameEventMgr Notify profiling, where interval is the period of time in milliseconds during which to accumulate stats.",
    "/diag tick <on|off> [threshold] to toggle tick profiling, optionally setting the long tick threshold in milliseconds.",
    "/diag object to count non-null service objects in ServiceObjectStore arrays.",
    "/diag recorder <on|off|dump> [thresholdMs] - slow tick history: a tick over the threshold (default three tick budgets) writes the last 300 ticks to SlowTick_*.json; dump writes it now.",
    "/diag trace <gc|cpu|contention> [seconds] to record a .nettrace of the server (like dotnet-trace) for up to 300 seconds.")]
    public class ECSDiagnosticsCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client == null || client.Player == null)
                return;

            if (IsSpammingCommand(client.Player, "diag"))
                return;

            if ((ePrivLevel) client.Account.PrivLevel < ePrivLevel.GM)
                return;

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            string subCommand = args[1].ToLowerInvariant();

            switch (subCommand)
            {
                case "object":
                {
                    Diagnostics.RequestServiceObjectCount();
                    DisplayMessage(client, "Service object count scheduled for next tick.");
                    break;
                }
                case "perf":
                {
                    if (args.Length < 3)
                    {
                        DisplaySyntax(client);
                        return;
                    }

                    if (args[2].Equals("on", StringComparison.OrdinalIgnoreCase))
                    {
                        if (args.Length > 3 && int.TryParse(args[3], out int duration) && duration > 0)
                        {
                            Diagnostics.RequestPerfCounters(true, GameLoop.GameLoopTime + duration * 60000);
                            DisplayMessage(client, $"Performance diagnostics logging turned on for {duration} minutes.");
                        }
                        else
                        {
                            Diagnostics.RequestPerfCounters(true);
                            DisplayMessage(client, "Performance diagnostics logging turned on.");
                        }
                    }
                    else if (args[2].Equals("off", StringComparison.OrdinalIgnoreCase))
                    {
                        Diagnostics.RequestPerfCounters(false);
                        DisplayMessage(client, "Performance diagnostics logging turned off.");
                    }
                    else
                        DisplaySyntax(client);

                    break;
                }
                case "notify":
                {
                    if (args.Length < 3)
                    {
                        DisplaySyntax(client);
                        return;
                    }

                    if (args[2].Equals("on", StringComparison.OrdinalIgnoreCase))
                    {
                        if (args.Length < 4 || !int.TryParse(args[3], out int interval) || interval <= 0)
                        {
                            DisplayMessage(client, "Invalid interval argument. Please specify a positive value in milliseconds.");
                            return;
                        }

                        Diagnostics.RequestGameEventMgrNotifyTimeReporting(true, interval);
                        DisplayMessage(client, "GameEventMgr Notify() logging turned on.");
                    }
                    else if (args[2].Equals("off", StringComparison.OrdinalIgnoreCase))
                    {
                        Diagnostics.RequestGameEventMgrNotifyTimeReporting(false);
                        DisplayMessage(client, "GameEventMgr Notify() logging turned off.");
                    }
                    else
                        DisplaySyntax(client);

                    break;
                }
                case "recorder":
                {
                    if (args.Length < 3)
                    {
                        DisplayMessage(client, $"Slow tick recorder is {(TickRecorder.FlightRecorderEnabled ? "on" : "off")}, threshold {TickRecorder.EffectiveFlightRecorderThresholdMs:F0}ms.");
                        return;
                    }

                    switch (args[2].ToLowerInvariant())
                    {
                        case "on":
                        {
                            if (args.Length > 3)
                            {
                                if (!int.TryParse(args[3], out int threshold) || threshold <= 0)
                                {
                                    DisplayMessage(client, "Invalid threshold argument. Please specify a positive value in milliseconds.");
                                    return;
                                }

                                TickRecorder.FlightRecorderThresholdMs = threshold;
                            }

                            TickRecorder.FlightRecorderEnabled = true;
                            DisplayMessage(client, $"Slow tick recorder turned on. Threshold is {TickRecorder.EffectiveFlightRecorderThresholdMs:F0}ms.");
                            break;
                        }
                        case "off":
                        {
                            TickRecorder.FlightRecorderEnabled = false;
                            DisplayMessage(client, "Slow tick recorder turned off.");
                            break;
                        }
                        case "dump":
                        {
                            TickRecorder.RequestDump();
                            DisplayMessage(client, $"Writing the last {TickRecorder.HistoryTicks} ticks to SlowTick_*.json in the server directory.");
                            break;
                        }
                        default:
                        {
                            DisplaySyntax(client);
                            break;
                        }
                    }

                    break;
                }
                case "trace":
                {
                    if (args.Length < 3 || !SelfTrace.Modes.Contains(args[2].ToLowerInvariant()))
                    {
                        DisplaySyntax(client);
                        return;
                    }

                    int seconds = SelfTrace.DefaultSeconds;

                    if (args.Length > 3 && (!int.TryParse(args[3], out seconds) || seconds <= 0 || seconds > SelfTrace.MaxSeconds))
                    {
                        DisplayMessage(client, $"Invalid duration. Please specify 1 to {SelfTrace.MaxSeconds} seconds.");
                        return;
                    }

                    string path = SelfTrace.Start(args[2].ToLowerInvariant(), seconds, result =>
                    {
                        if (client.Player != null)
                            ChatUtil.SendSystemMessage(client, result);
                    });

                    DisplayMessage(client, path == null
                        ? "A trace is already running."
                        : $"Tracing for {seconds} seconds to {path}.");
                    break;
                }
                case "tick":
                {
                    if (args.Length < 3)
                    {
                        DisplaySyntax(client);
                        return;
                    }

                    if (args[2].Equals("on", StringComparison.OrdinalIgnoreCase))
                    {
                        if (args.Length > 3)
                        {
                            if (!int.TryParse(args[3], out int threshold) || threshold <= 0)
                            {
                                DisplayMessage(client, "Invalid threshold argument. Please specify a positive value in milliseconds.");
                                return;
                            }

                            Diagnostics.LongTickThreshold = threshold;
                        }

                        Diagnostics.EnableTickProfiling = true;
                        DisplayMessage(client, $"Tick profiling turned on. Long tick threshold is set to {Diagnostics.LongTickThreshold}ms.");
                    }
                    else if (args[2].Equals("off", StringComparison.OrdinalIgnoreCase))
                    {
                        Diagnostics.EnableTickProfiling = false;
                        DisplayMessage(client, "Tick profiling turned off.");
                    }
                    else
                        DisplaySyntax(client);

                    break;
                }
                default:
                {
                    DisplaySyntax(client);
                    break;
                }
            }
        }
    }
}
