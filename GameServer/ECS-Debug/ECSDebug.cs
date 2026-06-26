using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime;
using System.Text.Json;
using System.Threading;
using DOL.Database.Diagnostics;
using DOL.Events;
using DOL.GS;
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
        private static StreamWriter _perfStreamWriter;
        private static bool _perfStreamWriterInitialized;
        private static DateTime _perfSessionStartUtc;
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
        private static long _perfSampleLastAllocatedBytes;
        private static Dictionary<DatabaseDiagnosticKey, DatabaseDiagnosticSnapshot> _perfSampleLastDatabaseSnapshots = new();
        private static readonly Dictionary<string, RollingPerfStats> _perfSampleCounterStats = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, RollingPerfStats> _perfSessionCounterStats = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, ApiEndpointPerfStats> _perfApiEndpointStats = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Lock _perfApiEndpointCountsLock = new();
        private static readonly Lock _perfCountersLock = new();
        private static readonly PostedActionPerfCollector _postedActionPerfCollector = new();
        private static readonly LongOperationPerfCollector _longOperationPerfCollector = new();

        // GameEventMgr Notify profiling fields.
        private static Dictionary<string, List<double>> _gameEventMgrNotifyTimes = new();
        private static bool _gameEventMgrNotifyProfilingEnabled;
        private static int _gameEventMgrNotifyTimerInterval;
        private static long _gameEventMgrNotifyTimerStartTick;
        private static Stopwatch _gameEventMgrNotifyStopwatch;
        private static readonly Lock _gameEventMgrNotifyLock = new();

        // State management for delayed start/stop.
        private static StateChangeRequest _perfCountersStateRequest = StateChangeRequest.None;
        private static bool _serviceObjectCountRequest;
        private static StateChangeRequest _notifyProfilingStateRequest = StateChangeRequest.None;
        private static int _notifyProfilingIntervalRequest;

        public static bool CheckServiceObjectCount { get; private set; }
        public static bool EnableTickProfiling { get; set; } = true;
        public static int LongTickThreshold { get; set; } = 25;
        public static bool IsPerfCountersEnabled => _perfCountersEnabled;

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

            if (!_perfStreamWriterInitialized)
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

        public static void BeginGameEventMgrNotify()
        {
            if (!_gameEventMgrNotifyProfilingEnabled)
                return;

            _gameEventMgrNotifyStopwatch = Stopwatch.StartNew();
        }

        public static void EndGameEventMgrNotify(DOLEvent e)
        {
            if (!_gameEventMgrNotifyProfilingEnabled)
                return;

            _gameEventMgrNotifyStopwatch.Stop();

            lock (_gameEventMgrNotifyLock)
            {
                if (_gameEventMgrNotifyTimes.TryGetValue(e.Name, out List<double> EventTimeValues))
                    EventTimeValues.Add(_gameEventMgrNotifyStopwatch.Elapsed.TotalMilliseconds);
                else
                {
                    EventTimeValues = [_gameEventMgrNotifyStopwatch.Elapsed.TotalMilliseconds];
                    _gameEventMgrNotifyTimes.TryAdd(e.Name, EventTimeValues);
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

        public static void RecordApiRequest(string endpoint, double elapsedMs = 0)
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
            if (!_perfCountersEnabled)
                return;

            _longOperationPerfCollector.Record(kind, name, elapsedMs, context);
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
                    if (_perfStreamWriterInitialized)
                    {
                        WritePerfSessionFooter();
                        _perfStreamWriter.Close();
                        _perfStreamWriter = null;
                        _perfStreamWriterInitialized = false;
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
                    List<object> counterSamples = new(_perfCounters.Count);

                    foreach (var counter in _perfCounters)
                    {
                        counterSamples.Add(new
                        {
                            id = counter.Key,
                            elapsedMs = Math.Round(counter.Value.Elapsed.TotalMilliseconds, 3)
                        });
                    }

                    DateTime nowUtc = DateTime.UtcNow;
                    Process process = Process.GetCurrentProcess();
                    TimeSpan currentCpuTime = process.TotalProcessorTime;
                    double wallMsSinceLastSample = Math.Max((nowUtc - _perfSampleLastUtc).TotalMilliseconds, 1);
                    double cpuMsSinceLastSample = Math.Max((currentCpuTime - _perfSampleLastCpuTime).TotalMilliseconds, 0);
                    double cpuRatePercent = cpuMsSinceLastSample / (wallMsSinceLastSample * Math.Max(Environment.ProcessorCount, 1)) * 100;
                    _perfSampleLastUtc = nowUtc;
                    _perfSampleLastCpuTime = currentCpuTime;

                    double sessionElapsedMs = Math.Max((nowUtc - _perfSessionStartUtc).TotalMilliseconds, 1);
                    long allocatedBytes = GC.GetTotalAllocatedBytes(false);
                    long allocatedBytesSinceLastSample = Math.Max(allocatedBytes - _perfSampleLastAllocatedBytes, 0);
                    double allocatedBytesPerSecond = allocatedBytesSinceLastSample / wallMsSinceLastSample * 1000.0;
                    _perfSampleLastAllocatedBytes = allocatedBytes;

                    GCMemoryInfo gcMemoryInfo = GC.GetGCMemoryInfo();
                    double gcPauseMs = Math.Max((GC.GetTotalPauseDuration().Ticks - _perfSessionGcPauseDurationStartTicks) / (double)TimeSpan.TicksPerMillisecond, 0);
                    double gcPausePercent = gcPauseMs / sessionElapsedMs * 100;
                    int gcGen0Count = Math.Max(GC.CollectionCount(0) - _perfSessionGcGen0StartCount, 0);
                    int gcGen1Count = Math.Max(GC.CollectionCount(1) - _perfSessionGcGen1StartCount, 0);
                    int gcGen2Count = Math.Max(GC.CollectionCount(2) - _perfSessionGcGen2StartCount, 0);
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
                        totalAllocatedBytes = allocatedBytes,
                        gcHeapSizeBytes = gcMemoryInfo.HeapSizeBytes,
                        gcFragmentedBytes = gcMemoryInfo.FragmentedBytes,
                        gcPausePct = Math.Round(gcPausePercent, 4),
                        gcCount = new
                        {
                            gen0 = gcGen0Count,
                            gen1 = gcGen1Count,
                            gen2 = gcGen2Count
                        },
                        monitorLockContention = lockContentionCount,
                        databaseOperations,
                        apiEndpointRequests,
                        postedActions,
                        longOperations,
                        latestCounters = counterSamples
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
            _perfSessionStartUtc = DateTime.UtcNow;
            _perfSessionPlayersOnlineAtStart = GetPlayersOnlineCount();
            Interlocked.Exchange(ref _perfSessionMonstersKilled, 0);
            Interlocked.Exchange(ref _perfSessionSpellsCast, 0);
            _perfSessionGcPauseDurationStartTicks = GC.GetTotalPauseDuration().Ticks;
            _perfSessionGcGen0StartCount = GC.CollectionCount(0);
            _perfSessionGcGen1StartCount = GC.CollectionCount(1);
            _perfSessionGcGen2StartCount = GC.CollectionCount(2);
            _perfSessionLockContentionStartCount = Monitor.LockContentionCount;
            _perfNextSampleTick = 0;
            _perfSampleCounterStats.Clear();
            _perfSessionCounterStats.Clear();
            lock (_perfApiEndpointCountsLock)
                _perfApiEndpointStats.Clear();
            _postedActionPerfCollector.Reset();
            _longOperationPerfCollector.Reset();

            Process process = Process.GetCurrentProcess();
            _perfSampleLastUtc = _perfSessionStartUtc;
            _perfSampleLastCpuTime = process.TotalProcessorTime;
            _perfSampleLastAllocatedBytes = GC.GetTotalAllocatedBytes(false);
            _perfSampleLastDatabaseSnapshots = GetDatabaseSnapshotsByKey();

            string filePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"Perf_{DateTime.Now.ToFileTime()}.jsonl");
            _perfStreamWriter = new StreamWriter(filePath, false);
            _perfStreamWriterInitialized = true;

            WritePerfJsonRecord(new
            {
                type = "session_start",
                utcStart = _perfSessionStartUtc,
                feature_echoes = Properties.FEATURE_ECHOES,
                playersOnlineAtStart = _perfSessionPlayersOnlineAtStart,
                processId = process.Id,
                processName = process.ProcessName,
                environmentProcessorCount = Environment.ProcessorCount,
                serverGc = System.Runtime.GCSettings.IsServerGC,
                countersTracked = new[]
                {
                    "monstersKilled",
                    "spellsCast",
                    "tps",
                    "gcPausePct",
                    "gcCount",
                    "gcHeapSizeBytes",
                    "allocatedBytesPerSec",
                    "cpuRatePct",
                    "monitorLockContention",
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
                apiEndpointRequests,
                postedActionsSummary,
                longOperationsSummary
            });
        }

        private static void RecordCounterMeasurement(string id, double elapsedMs)
        {
            elapsedMs = Math.Max(elapsedMs, 0);
            RecordCounterMeasurement(_perfSampleCounterStats, id, elapsedMs);
            RecordCounterMeasurement(_perfSessionCounterStats, id, elapsedMs);
        }

        private static void RecordCounterMeasurement(Dictionary<string, RollingPerfStats> statsById, string id, double elapsedMs)
        {
            if (!statsById.TryGetValue(id, out RollingPerfStats stats))
            {
                stats = new RollingPerfStats(id);
                statsById[id] = stats;
            }

            stats.Record(elapsedMs);
        }

        private static PerfCounterSampleReport GetCounterStatsSampleAndReset()
        {
            PerfCounterSampleReport report = CreateCounterStatsReport(_perfSampleCounterStats.Values);
            _perfSampleCounterStats.Clear();
            return report;
        }

        private static PerfCounterSampleReport GetCounterStatsSessionSummary()
        {
            return CreateCounterStatsReport(_perfSessionCounterStats.Values);
        }

        private static PerfCounterSampleReport CreateCounterStatsReport(IEnumerable<RollingPerfStats> stats)
        {
            List<RollingPerfStats> snapshot = stats.ToList();
            List<object> counters = snapshot
                .Select(static stat => (object) stat.ToJsonObject())
                .OrderByDescending(static counter => ((CounterJson) counter).totalMs)
                .ToList();

            object tickWindow = null;

            foreach (RollingPerfStats stat in snapshot)
            {
                if (string.Equals(stat.Id, GameLoop.THREAD_NAME, StringComparison.OrdinalIgnoreCase))
                {
                    tickWindow = stat.ToTickWindowJsonObject();
                    break;
                }
            }

            return new PerfCounterSampleReport
            {
                tickWindow = tickWindow,
                counters = counters,
                topByTotalMs = counters.Take(20).ToList(),
                topByMaxMs = snapshot
                    .OrderByDescending(static stat => stat.MaxMs)
                    .Take(20)
                    .Select(static stat => (object) stat.ToJsonObject())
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
                    snapshot[entry.Key] = new
                    {
                        count,
                        averageMs = Math.Round(averageMs, 3),
                        maxMs = Math.Round(entry.Value.MaxElapsedMs, 3)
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
        }

        private readonly record struct DatabaseDiagnosticKey(string TableName, string Operation);

        private sealed class PerfCounterSampleReport
        {
            public object tickWindow { get; set; }
            public List<object> counters { get; set; } = [];
            public List<object> topByTotalMs { get; set; } = [];
            public List<object> topByMaxMs { get; set; } = [];
        }

        private sealed class RollingPerfStats
        {
            private const int MaxPercentileValues = 10000;
            private readonly List<double> _values = new();

            public string Id { get; }
            public long Count { get; private set; }
            public long OverBudgetCount { get; private set; }
            public double TotalMs { get; private set; }
            public double MaxMs { get; private set; }

            public RollingPerfStats(string id)
            {
                Id = id;
            }

            public void Record(double elapsedMs)
            {
                Count++;
                TotalMs += elapsedMs;
                MaxMs = Math.Max(MaxMs, elapsedMs);

                if (GameLoop.TickDuration > 0 && elapsedMs > GameLoop.TickDuration)
                    OverBudgetCount++;

                if (_values.Count < MaxPercentileValues)
                    _values.Add(elapsedMs);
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
                    p95Ms = Math.Round(GetPercentile(95), 3),
                    p99Ms = Math.Round(GetPercentile(99), 3),
                    overBudgetCount = OverBudgetCount
                };
            }

            public TickWindowJson ToTickWindowJsonObject()
            {
                return new()
                {
                    ticks = Count,
                    avgMs = Count == 0 ? 0 : Math.Round(TotalMs / Count, 3),
                    maxMs = Math.Round(MaxMs, 3),
                    p95Ms = Math.Round(GetPercentile(95), 3),
                    p99Ms = Math.Round(GetPercentile(99), 3),
                    overBudgetTicks = OverBudgetCount
                };
            }

            private double GetPercentile(int percentile)
            {
                if (_values.Count == 0)
                    return 0;

                List<double> sorted = new(_values);
                sorted.Sort();
                int index = (int) Math.Ceiling(percentile / 100.0 * sorted.Count) - 1;
                index = Math.Clamp(index, 0, sorted.Count - 1);
                return sorted[index];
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
                string key = kind + "\n" + name + "\n" + context;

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
                stats.MaxMs = Math.Max(stats.MaxMs, elapsedMs);
            }

            private static LongOperationPerfReport CreateReport(IEnumerable<LongOperationPerfStats> stats)
            {
                List<LongOperationPerfStats> snapshot = stats.ToList();
                long totalCount = snapshot.Sum(static stat => stat.Count);

                return new()
                {
                    totalCount = totalCount,
                    topByTotalMs = snapshot
                        .OrderByDescending(static stat => stat.TotalMs)
                        .Take(TopOperationCount)
                        .Select(static stat => stat.ToJsonObject())
                        .ToList(),
                    topByMaxMs = snapshot
                        .OrderByDescending(static stat => stat.MaxMs)
                        .Take(TopOperationCount)
                        .Select(static stat => stat.ToJsonObject())
                        .ToList()
                };
            }
        }

        private sealed class LongOperationPerfStats
        {
            public readonly string Kind;
            public readonly string Name;
            public readonly string Context;
            public long Count;
            public double TotalMs;
            public double MaxMs;

            public LongOperationPerfStats(string kind, string name, string context)
            {
                Kind = kind;
                Name = name;
                Context = context;
            }

            public object ToJsonObject()
            {
                return new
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
            public List<object> topByTotalMs { get; set; } = [];
            public List<object> topByMaxMs { get; set; } = [];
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

                return new PostedActionPerfReport
                {
                    totalCount = totalCount,
                    totalElapsedMs = Math.Round(totalElapsedMs, 3),
                    actions = snapshot
                        .OrderByDescending(static stat => stat.TotalMs)
                        .Select(static stat => stat.ToJsonObject())
                        .ToList(),
                    topByTotalMs = snapshot
                        .OrderByDescending(static stat => stat.TotalMs)
                        .Take(TopActionCount)
                        .Select(static stat => stat.ToJsonObject())
                        .ToList(),
                    topByMaxMs = snapshot
                        .OrderByDescending(static stat => stat.MaxMs)
                        .Take(TopActionCount)
                        .Select(static stat => stat.ToJsonObject())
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

            public object ToJsonObject()
            {
                return new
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
            public List<object> actions { get; set; } = [];
            public List<object> topByTotalMs { get; set; } = [];
            public List<object> topByMaxMs { get; set; } = [];
        }

        private static void WritePerfJsonRecord(object record)
        {
            _perfStreamWriter.WriteLine(JsonSerializer.Serialize(record, _perfJsonSerializerOptions));
            _perfStreamWriter.Flush();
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
    "/diag object to count non-null service objects in ServiceObjectStore arrays.")]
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
