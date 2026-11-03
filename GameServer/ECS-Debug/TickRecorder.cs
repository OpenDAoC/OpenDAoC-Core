using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS;
using DOL.Logging;

namespace ECS.Debug
{
    /// <summary>
    /// Always-on, allocation-free record of the last few hundred game-loop ticks: time and loop-thread
    /// allocation per tick step, and the GCs that ran during each tick.
    /// <para>
    /// While /diag perf runs, each over-budget tick is written to the perf report as a "slow_tick" record.
    /// Independently, a tick over <see cref="FlightRecorderThresholdMs"/> writes the surrounding history to
    /// SlowTick_*.json, so rare spikes are caught without a perf session running.
    /// </para>
    /// All members except <see cref="AddWorkerAllocatedBytes"/> and <see cref="NoteLongOperation"/> run on the game-loop thread.
    /// </summary>
    public static class TickRecorder
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public const int HistoryTicks = 300;
        private const int PostTriggerTicks = 30;
        private const int MaxDumpFiles = 50;
        private const int RecentLongOperationCount = 128;
        private static readonly TimeSpan DumpCooldown = TimeSpan.FromMinutes(5);

        private static string[] _stepNames = [];
        private static TickRecord[] _history = [];
        private static long _tickCount;
        private static TickRecord _current;
        private static int _currentStep = -1;
        private static long _stepStartTimestamp;
        private static long _stepStartThreadAllocated;
        private static long _stepStartWorkerAllocated;
        private static long _workerAllocatedBytes;
        private static long _previousTickStartTimestamp;
        private static long _previousTickEndPauseTicks;

        // Per-step allocation totals for /diag perf samples and the session summary.
        private static long[] _sampleStepAllocatedBytes = [];
        private static long[] _sessionStepAllocatedBytes = [];

        private static long _dumpAtTickCount = -1;
        private static long _dumpTriggerTickCount;
        private static bool _dumpRequested;
        private static long _nextDumpAllowedTimestamp;

        private static readonly Lock _recentLongOperationsLock = new();
        private static readonly LongOperationNote[] _recentLongOperations = new LongOperationNote[RecentLongOperationCount];
        private static int _recentLongOperationNext;

        public static bool FlightRecorderEnabled { get; set; } = true;

        /// <summary>Tick time that triggers a SlowTick dump. 0 means three tick budgets.</summary>
        public static double FlightRecorderThresholdMs { get; set; }

        public static double EffectiveFlightRecorderThresholdMs => FlightRecorderThresholdMs > 0 ? FlightRecorderThresholdMs : GameLoop.TickDuration * 3;

        public static IReadOnlyList<string> StepNames => _stepNames;

        public static void SetSteps(IReadOnlyList<string> stepNames)
        {
            _stepNames = stepNames.ToArray();
            _history = new TickRecord[HistoryTicks];

            for (int i = 0; i < _history.Length; i++)
                _history[i] = new(_stepNames.Length);

            _sampleStepAllocatedBytes = new long[_stepNames.Length];
            _sessionStepAllocatedBytes = new long[_stepNames.Length];
            _tickCount = 0;
            _dumpAtTickCount = -1;
        }

        /// <summary>Called by tick executor workers after each batch of work, with what that batch allocated.</summary>
        public static void AddWorkerAllocatedBytes(long bytes)
        {
            if (bytes > 0)
                Interlocked.Add(ref _workerAllocatedBytes, bytes);
        }

        public static void NoteLongOperation(string kind, string name, double elapsedMs, string context)
        {
            LongOperationNote note = new(Stopwatch.GetTimestamp(), kind, name, elapsedMs, context);

            lock (_recentLongOperationsLock)
            {
                _recentLongOperations[_recentLongOperationNext] = note;
                _recentLongOperationNext = (_recentLongOperationNext + 1) % RecentLongOperationCount;
            }
        }

        public static void BeginTick()
        {
            if (_history.Length == 0)
                return;

            long now = Stopwatch.GetTimestamp();
            TickRecord record = _history[_tickCount % _history.Length];
            record.Index = _tickCount;
            record.StartTimestamp = now;
            record.Utc = DateTime.UtcNow;
            record.GameLoopTime = GameLoop.GameLoopTime;
            record.SinceLastStartMs = _previousTickStartTimestamp == 0 ? 0 : Stopwatch.GetElapsedTime(_previousTickStartTimestamp, now).TotalMilliseconds;
            record.StartPauseTicks = GC.GetTotalPauseDuration().Ticks;
            record.WaitGcPauseMs = _previousTickEndPauseTicks == 0 ? 0 : TicksToMs(record.StartPauseTicks - _previousTickEndPauseTicks);
            record.StartGen0 = GC.CollectionCount(0);
            record.StartGen1 = GC.CollectionCount(1);
            record.StartGen2 = GC.CollectionCount(2);
            record.HasGc = false;
            Array.Clear(record.StepMs);
            Array.Clear(record.StepAllocatedBytes);
            _previousTickStartTimestamp = now;
            _current = record;
        }

        public static void BeginStep(int stepIndex)
        {
            if (_current == null)
                return;

            _currentStep = stepIndex;
            _stepStartThreadAllocated = GC.GetAllocatedBytesForCurrentThread();
            _stepStartWorkerAllocated = Volatile.Read(ref _workerAllocatedBytes);
            _stepStartTimestamp = Stopwatch.GetTimestamp();
        }

        public static void EndStep(int stepIndex)
        {
            if (_current == null || _currentStep != stepIndex || stepIndex >= _current.StepMs.Length)
                return;

            long now = Stopwatch.GetTimestamp();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - _stepStartThreadAllocated +
                Volatile.Read(ref _workerAllocatedBytes) - _stepStartWorkerAllocated;

            _current.StepMs[stepIndex] = Stopwatch.GetElapsedTime(_stepStartTimestamp, now).TotalMilliseconds;
            _current.StepAllocatedBytes[stepIndex] = allocated;
            _sampleStepAllocatedBytes[stepIndex] += allocated;
            _sessionStepAllocatedBytes[stepIndex] += allocated;
            _currentStep = -1;
        }

        public static void EndTick()
        {
            TickRecord record = _current;

            if (record == null)
                return;

            _current = null;
            long now = Stopwatch.GetTimestamp();
            record.TotalMs = Stopwatch.GetElapsedTime(record.StartTimestamp, now).TotalMilliseconds;
            long endPauseTicks = GC.GetTotalPauseDuration().Ticks;
            record.GcPauseMs = TicksToMs(endPauseTicks - record.StartPauseTicks);
            _previousTickEndPauseTicks = endPauseTicks;
            record.Gen0 = GC.CollectionCount(0) - record.StartGen0;
            record.Gen1 = GC.CollectionCount(1) - record.StartGen1;
            record.Gen2 = GC.CollectionCount(2) - record.StartGen2;
            record.AllocatedBytes = 0;

            foreach (long bytes in record.StepAllocatedBytes)
                record.AllocatedBytes += bytes;

            if (record.Gen0 + record.Gen1 + record.Gen2 > 0)
            {
                // The newest GC of any kind; with several in one tick it is the last (and usually the largest).
                GCMemoryInfo info = GC.GetGCMemoryInfo(GCKind.Any);
                double pauseMs = 0;

                foreach (TimeSpan pause in info.PauseDurations)
                    pauseMs += pause.TotalMilliseconds;

                record.HasGc = true;
                record.Gc = new(info.Index, info.Generation, pauseMs, info.PromotedBytes, info.HeapSizeBytes, info.Compacted, info.Concurrent);
            }

            _tickCount++;

            if (record.TotalMs > GameLoop.TickDuration && Diagnostics.IsPerfCountersEnabled)
                Diagnostics.WriteSlowTick(record, _stepNames, GetLongOperationsSince(record.StartTimestamp));

            CheckFlightRecorder(record, now);
        }

        /// <summary>Per-step loop allocation since the previous call, largest first.</summary>
        public static List<StepAllocation> GetSampleStepAllocationsAndReset()
        {
            List<StepAllocation> result = GetStepAllocations(_sampleStepAllocatedBytes);
            Array.Clear(_sampleStepAllocatedBytes);
            return result;
        }

        public static List<StepAllocation> GetSessionStepAllocations()
        {
            return GetStepAllocations(_sessionStepAllocatedBytes);
        }

        public static void ResetPerfSession()
        {
            Array.Clear(_sampleStepAllocatedBytes);
            Array.Clear(_sessionStepAllocatedBytes);
        }

        /// <summary>Writes the recorded history now, as if a slow tick had triggered it.</summary>
        public static void RequestDump()
        {
            _dumpTriggerTickCount = Math.Max(_tickCount - 1, 0);
            _dumpRequested = true;
            _dumpAtTickCount = _tickCount;
        }

        private static List<StepAllocation> GetStepAllocations(long[] bytesByStep)
        {
            List<StepAllocation> result = new();

            for (int i = 0; i < bytesByStep.Length && i < _stepNames.Length; i++)
            {
                if (bytesByStep[i] > 0)
                    result.Add(new(_stepNames[i], bytesByStep[i]));
            }

            result.Sort(static (left, right) => right.Bytes.CompareTo(left.Bytes));
            return result;
        }

        private static void CheckFlightRecorder(TickRecord record, long now)
        {
            if (GameLoop.IsManualMode)
                return;

            if (_dumpAtTickCount < 0)
            {
                if (!FlightRecorderEnabled || record.TotalMs < EffectiveFlightRecorderThresholdMs || now < _nextDumpAllowedTimestamp)
                    return;

                // Keep recording a little so the dump shows how the loop recovered.
                _dumpTriggerTickCount = record.Index;
                _dumpRequested = false;
                _dumpAtTickCount = _tickCount + PostTriggerTicks;
                return;
            }

            if (_tickCount < _dumpAtTickCount)
                return;

            _dumpAtTickCount = -1;
            _nextDumpAllowedTimestamp = now + (long) (DumpCooldown.TotalSeconds * Stopwatch.Frequency);

            try
            {
                List<TickSnapshot> ticks = new(_history.Length);
                long first = Math.Max(_tickCount - _history.Length, 0);

                for (long i = first; i < _tickCount; i++)
                    ticks.Add(new(_history[i % _history.Length]));

                DumpRequest request = new(
                    _dumpRequested,
                    _dumpTriggerTickCount,
                    EffectiveFlightRecorderThresholdMs,
                    GameLoop.TickDuration,
                    ClientService.Instance?.GetPlayers().Count ?? 0,
                    _stepNames,
                    ticks,
                    GetLongOperationsSince(ticks.Count > 0 ? ticks[0].StartTimestamp : 0));

                Task.Run(() => WriteDump(request));
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error("Failed to capture slow tick history.", e);
            }
        }

        private static void WriteDump(DumpRequest request)
        {
            try
            {
                string directory = AppDomain.CurrentDomain.BaseDirectory;
                string path = Path.Combine(directory, $"SlowTick_{DateTime.Now.ToFileTime()}.json");

                using (FileStream stream = new(path, FileMode.Create, FileAccess.Write, FileShare.Read))
                using (Utf8JsonWriter writer = new(stream))
                {
                    TickSnapshot trigger = request.Ticks.FirstOrDefault(tick => tick.Index == request.TriggerTick) ?? request.Ticks.LastOrDefault();

                    writer.WriteStartObject();
                    writer.WriteString("type", "slow_tick_history");
                    writer.WriteString("reason", request.Requested ? "requested" : "threshold");
                    writer.WriteString("utc", DateTime.UtcNow);
                    writer.WriteNumber("processId", Environment.ProcessId);
                    writer.WriteString("build", Diagnostics.BuildVersion);
                    writer.WriteNumber("tickBudgetMs", Math.Round(request.TickBudgetMs, 3));
                    writer.WriteNumber("thresholdMs", Math.Round(request.ThresholdMs, 3));
                    writer.WriteNumber("playersOnline", request.PlayersOnline);
                    writer.WriteNumber("triggerTick", request.TriggerTick);

                    if (trigger != null)
                    {
                        writer.WritePropertyName("trigger");
                        WriteTick(writer, trigger, request.StepNames, true);
                    }

                    writer.WriteStartArray("stepNames");
                    foreach (string stepName in request.StepNames)
                        writer.WriteStringValue(stepName);
                    writer.WriteEndArray();

                    // Compact rows: stepMs/stepAllocBytes line up with stepNames.
                    writer.WriteStartArray("ticks");
                    foreach (TickSnapshot tick in request.Ticks)
                        WriteTick(writer, tick, request.StepNames, false);
                    writer.WriteEndArray();

                    writer.WriteStartArray("longOperations");
                    foreach (LongOperationNote note in request.LongOperations)
                        WriteLongOperation(writer, note);
                    writer.WriteEndArray();

                    writer.WriteEndObject();
                }

                if (log.IsWarnEnabled)
                {
                    TickSnapshot trigger = request.Ticks.FirstOrDefault(tick => tick.Index == request.TriggerTick);
                    log.Warn(trigger == null || request.Requested
                        ? $"Tick history written to {path}"
                        : $"Slow tick {trigger.TotalMs:F1}ms (gc pause {trigger.GcPauseMs:F1}ms, {trigger.Gen0}/{trigger.Gen1}/{trigger.Gen2} gen0/1/2) - history written to {path}. Slowest steps: {DescribeTopSteps(trigger, request.StepNames)}");
                }

                DeleteOldDumps(directory);
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error("Failed to write slow tick history.", e);
            }
        }

        internal static void WriteTick(Utf8JsonWriter writer, TickSnapshot tick, IReadOnlyList<string> stepNames, bool namedSteps)
        {
            writer.WriteStartObject();
            writer.WriteNumber("tick", tick.Index);
            writer.WriteString("utc", tick.Utc);
            writer.WriteNumber("gameLoopTime", tick.GameLoopTime);
            writer.WriteNumber("totalMs", Math.Round(tick.TotalMs, 3));
            writer.WriteNumber("sinceLastStartMs", Math.Round(tick.SinceLastStartMs, 3));
            writer.WriteNumber("loopAllocBytes", tick.AllocatedBytes);
            writer.WriteNumber("gcPauseMs", Math.Round(tick.GcPauseMs, 3));
            writer.WriteNumber("waitGcPauseMs", Math.Round(tick.WaitGcPauseMs, 3));

            if (tick.Gen0 + tick.Gen1 + tick.Gen2 > 0)
            {
                writer.WriteStartObject("gcCount");
                writer.WriteNumber("gen0", tick.Gen0);
                writer.WriteNumber("gen1", tick.Gen1);
                writer.WriteNumber("gen2", tick.Gen2);
                writer.WriteEndObject();
            }

            if (tick.HasGc)
            {
                writer.WriteStartObject("lastGc");
                writer.WriteNumber("index", tick.Gc.Index);
                writer.WriteNumber("generation", tick.Gc.Generation);
                writer.WriteNumber("pauseMs", Math.Round(tick.Gc.PauseMs, 3));
                writer.WriteNumber("promotedBytes", tick.Gc.PromotedBytes);
                writer.WriteNumber("heapSizeBytes", tick.Gc.HeapSizeBytes);
                writer.WriteBoolean("compacted", tick.Gc.Compacted);
                writer.WriteBoolean("concurrent", tick.Gc.Concurrent);
                writer.WriteEndObject();
            }

            if (namedSteps)
            {
                writer.WriteStartArray("steps");
                foreach (int i in Enumerable.Range(0, tick.StepMs.Length).OrderByDescending(i => tick.StepMs[i]))
                {
                    if (tick.StepMs[i] < 0.01 && tick.StepAllocatedBytes[i] == 0)
                        continue;

                    writer.WriteStartObject();
                    writer.WriteString("step", i < stepNames.Count ? stepNames[i] : i.ToString());
                    writer.WriteNumber("ms", Math.Round(tick.StepMs[i], 3));
                    writer.WriteNumber("allocBytes", tick.StepAllocatedBytes[i]);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            else
            {
                writer.WriteStartArray("stepMs");
                foreach (double ms in tick.StepMs)
                    writer.WriteNumberValue(Math.Round(ms, 3));
                writer.WriteEndArray();

                writer.WriteStartArray("stepAllocBytes");
                foreach (long bytes in tick.StepAllocatedBytes)
                    writer.WriteNumberValue(bytes);
                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        internal static void WriteLongOperation(Utf8JsonWriter writer, LongOperationNote note)
        {
            writer.WriteStartObject();
            writer.WriteString("kind", note.Kind);
            writer.WriteString("name", note.Name);
            writer.WriteNumber("ms", Math.Round(note.ElapsedMs, 3));

            if (note.Context != null)
                writer.WriteString("context", note.Context);

            writer.WriteEndObject();
        }

        private static string DescribeTopSteps(TickSnapshot tick, IReadOnlyList<string> stepNames)
        {
            return string.Join(", ", Enumerable.Range(0, tick.StepMs.Length)
                .OrderByDescending(i => tick.StepMs[i])
                .Take(3)
                .Select(i => $"{(i < stepNames.Count ? stepNames[i] : i.ToString())}={tick.StepMs[i]:F1}ms"));
        }

        private static void DeleteOldDumps(string directory)
        {
            foreach (FileInfo file in new DirectoryInfo(directory).EnumerateFiles("SlowTick_*.json")
                .OrderByDescending(static file => file.LastWriteTimeUtc)
                .Skip(MaxDumpFiles))
            {
                try
                {
                    file.Delete();
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal static List<LongOperationNote> GetLongOperationsSince(long timestamp)
        {
            List<LongOperationNote> result = new();

            lock (_recentLongOperationsLock)
            {
                foreach (LongOperationNote note in _recentLongOperations)
                {
                    if (note != null && note.Timestamp >= timestamp)
                        result.Add(note);
                }
            }

            result.Sort(static (left, right) => right.ElapsedMs.CompareTo(left.ElapsedMs));
            return result;
        }

        private static double TicksToMs(long ticks)
        {
            return Math.Max(ticks, 0) / (double) TimeSpan.TicksPerMillisecond;
        }

        public readonly record struct StepAllocation(string Step, long Bytes);

        internal sealed record LongOperationNote(long Timestamp, string Kind, string Name, double ElapsedMs, string Context);

        internal readonly record struct GcDetail(long Index, int Generation, double PauseMs, long PromotedBytes, long HeapSizeBytes, bool Compacted, bool Concurrent);

        private sealed record DumpRequest(
            bool Requested,
            long TriggerTick,
            double ThresholdMs,
            double TickBudgetMs,
            int PlayersOnline,
            string[] StepNames,
            List<TickSnapshot> Ticks,
            List<LongOperationNote> LongOperations);

        internal class TickSnapshot
        {
            public long Index;
            public long StartTimestamp;
            public DateTime Utc;
            public long GameLoopTime;
            public double SinceLastStartMs;
            public double TotalMs;
            public long AllocatedBytes;
            public double GcPauseMs;
            public double WaitGcPauseMs;
            public int Gen0;
            public int Gen1;
            public int Gen2;
            public bool HasGc;
            public GcDetail Gc;
            public double[] StepMs;
            public long[] StepAllocatedBytes;

            protected TickSnapshot() { }

            public TickSnapshot(TickSnapshot source)
            {
                Index = source.Index;
                StartTimestamp = source.StartTimestamp;
                Utc = source.Utc;
                GameLoopTime = source.GameLoopTime;
                SinceLastStartMs = source.SinceLastStartMs;
                TotalMs = source.TotalMs;
                AllocatedBytes = source.AllocatedBytes;
                GcPauseMs = source.GcPauseMs;
                WaitGcPauseMs = source.WaitGcPauseMs;
                Gen0 = source.Gen0;
                Gen1 = source.Gen1;
                Gen2 = source.Gen2;
                HasGc = source.HasGc;
                Gc = source.Gc;
                StepMs = (double[]) source.StepMs.Clone();
                StepAllocatedBytes = (long[]) source.StepAllocatedBytes.Clone();
            }
        }

        /// <summary>A reusable history slot, overwritten every <see cref="HistoryTicks"/> ticks.</summary>
        internal sealed class TickRecord : TickSnapshot
        {
            public long StartPauseTicks;
            public int StartGen0;
            public int StartGen1;
            public int StartGen2;

            public TickRecord(int stepCount)
            {
                StepMs = new double[stepCount];
                StepAllocatedBytes = new long[stepCount];
            }
        }
    }
}
