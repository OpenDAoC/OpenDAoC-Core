using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using DOL.Logging;

namespace ECS.Debug
{
    /// <summary>
    /// Captures a step-by-step breakdown of an operation only while /diag perf is active.
    /// The trace is written to the perf report and server log only when the full operation
    /// exceeds the configured long-tick threshold.
    /// </summary>
    public sealed class SlowOperationTrace : IDisposable
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private readonly string _kind;
        private readonly string _name;
        private readonly string _context;
        private readonly long _startedTimestamp;
        private readonly List<Step> _steps = new(12);
        private long _lastTimestamp;
        private bool _disposed;

        private SlowOperationTrace(string kind, string name, string context)
        {
            _kind = kind;
            _name = name;
            _context = context;
            _startedTimestamp = Stopwatch.GetTimestamp();
            _lastTimestamp = _startedTimestamp;
        }

        public static SlowOperationTrace Start(string kind, string name, string context = null)
        {
            return Diagnostics.IsPerfCountersEnabled ? new(kind, name, context) : null;
        }

        public void Mark(string stepName)
        {
            long now = Stopwatch.GetTimestamp();
            _steps.Add(new(stepName, Stopwatch.GetElapsedTime(_lastTimestamp, now).TotalMilliseconds));
            _lastTimestamp = now;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            long completedTimestamp = Stopwatch.GetTimestamp();
            double remainderMs = Stopwatch.GetElapsedTime(_lastTimestamp, completedTimestamp).TotalMilliseconds;

            if (remainderMs >= 0.01)
                _steps.Add(new("completion", remainderMs));

            double totalMs = Stopwatch.GetElapsedTime(_startedTimestamp, completedTimestamp).TotalMilliseconds;

            if (totalMs <= Diagnostics.LongTickThreshold)
                return;

            Diagnostics.RecordLongOperation(_kind, _name, totalMs, _context);

            foreach (Step step in _steps)
                Diagnostics.RecordLongOperation($"{_kind}.step", $"{_name}:{step.Name}", step.ElapsedMs, _context);

            if (log.IsWarnEnabled)
            {
                string breakdown = string.Join(", ", _steps
                    .OrderByDescending(static step => step.ElapsedMs)
                    .Select(static step => $"{step.Name}={step.ElapsedMs:F3}ms"));
                log.Warn($"Slow {_kind} {_name} Context: {_context ?? "<none>"} Total: {totalMs:F3}ms Steps: {breakdown}");
            }
        }

        private readonly record struct Step(string Name, double ElapsedMs);
    }
}
