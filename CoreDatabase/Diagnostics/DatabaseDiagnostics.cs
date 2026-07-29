using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Linq;
using System.Threading;

namespace DOL.Database.Diagnostics
{
    public readonly record struct DatabaseDiagnosticEvent(
        string TableName,
        string Operation,
        long ElapsedMs,
        long Rows,
        string CommandText = null);

    public sealed record DatabaseDiagnosticSnapshot(
        string TableName,
        string Operation,
        long Count,
        long Rows,
        long TotalElapsedMs,
        long MaxElapsedMs)
    {
        public double AverageElapsedMs => Count <= 0 ? 0 : (double) TotalElapsedMs / Count;
        public double AverageRows => Count <= 0 ? 0 : (double) Rows / Count;
    }

    public static class DatabaseDiagnostics
    {
        public const string MeterName = "GameServer.DatabaseMetrics";

        private static readonly Meter Meter = new(MeterName);
        private static readonly Counter<long> OperationCounter = Meter.CreateCounter<long>(
            "daoc.database.operation.count",
            description: "Number of database operations by table and operation");

        private static readonly Histogram<double> OperationDuration = Meter.CreateHistogram<double>(
            "daoc.database.operation.duration",
            unit: "ms",
            description: "Database operation duration by table and operation");

        private static readonly Histogram<long> OperationRows = Meter.CreateHistogram<long>(
            "daoc.database.operation.rows",
            description: "Rows or objects touched by database operation");

        private static readonly ConcurrentDictionary<DiagnosticKey, DiagnosticStats> Stats = new();
        private static readonly AsyncLocal<ScopedObserver> CurrentObserver = new();
        private static Func<bool> _globalAggregationEnabled = static () => true;

        public static event Action<DatabaseDiagnosticEvent> OperationRecorded;

        public static bool IsRecordingEnabled =>
            IsGlobalAggregationEnabled || CurrentObserver.Value != null || OperationRecorded != null;

        public static void ConfigureGlobalAggregation(Func<bool> enabledProvider)
        {
            ArgumentNullException.ThrowIfNull(enabledProvider);
            Volatile.Write(ref _globalAggregationEnabled, enabledProvider);
        }

        public static IDisposable BeginScope(Action<DatabaseDiagnosticEvent> observer)
        {
            ArgumentNullException.ThrowIfNull(observer);

            ScopedObserver scopedObserver = new(observer, CurrentObserver.Value);
            CurrentObserver.Value = scopedObserver;
            return scopedObserver;
        }

        public static void Record(string tableName, string operation, long elapsedMs, long rows = 0, string commandText = null)
        {
            bool aggregateGlobally = IsGlobalAggregationEnabled;
            ScopedObserver scopedObserver = CurrentObserver.Value;
            Action<DatabaseDiagnosticEvent> operationRecorded = OperationRecorded;
            if (!aggregateGlobally && scopedObserver == null && operationRecorded == null)
                return;

            if (string.IsNullOrWhiteSpace(tableName))
                tableName = "unknown";

            if (string.IsNullOrWhiteSpace(operation))
                operation = "unknown";

            elapsedMs = Math.Max(0, elapsedMs);
            rows = Math.Max(0, rows);

            if (aggregateGlobally)
            {
                var key = new DiagnosticKey(tableName, operation);
                DiagnosticStats stats = Stats.GetOrAdd(key, static key => new DiagnosticStats(key.TableName, key.Operation));
                stats.Record(elapsedMs, rows);

                KeyValuePair<string, object>[] tags = stats.Tags;
                OperationCounter.Add(1, tags);
                OperationDuration.Record(elapsedMs, tags);
                OperationRows.Record(rows, tags);
            }

            if (scopedObserver != null || operationRecorded != null)
            {
                DatabaseDiagnosticEvent diagnosticEvent = new(tableName, operation, elapsedMs, rows, commandText);
                scopedObserver?.Record(diagnosticEvent);

                if (operationRecorded != null)
                {
                    try
                    {
                        operationRecorded(diagnosticEvent);
                    }
                    catch
                    {
                        // Diagnostics observers must never affect database operations.
                    }
                }
            }
        }

        private static bool IsGlobalAggregationEnabled
        {
            get
            {
                Func<bool> enabledProvider = Volatile.Read(ref _globalAggregationEnabled);
                try
                {
                    return enabledProvider();
                }
                catch
                {
                    return true;
                }
            }
        }

        public static IReadOnlyList<DatabaseDiagnosticSnapshot> GetSnapshots()
        {
            return Stats
                .Select(kv => kv.Value.ToSnapshot(kv.Key.TableName, kv.Key.Operation))
                .OrderByDescending(snapshot => snapshot.TotalElapsedMs)
                .ThenByDescending(snapshot => snapshot.Count)
                .ToArray();
        }

        public static void Reset()
        {
            Stats.Clear();
        }

        private readonly record struct DiagnosticKey(string TableName, string Operation);

        private sealed class ScopedObserver : IDisposable
        {
            private readonly Action<DatabaseDiagnosticEvent> _observer;
            private readonly ScopedObserver _parent;
            private bool _disposed;

            public ScopedObserver(Action<DatabaseDiagnosticEvent> observer, ScopedObserver parent)
            {
                _observer = observer;
                _parent = parent;
            }

            public void Record(DatabaseDiagnosticEvent diagnosticEvent)
            {
                try
                {
                    _observer(diagnosticEvent);
                }
                catch
                {
                    // Scoped diagnostics observers must never affect database operations.
                }

                _parent?.Record(diagnosticEvent);
            }

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                if (ReferenceEquals(CurrentObserver.Value, this))
                    CurrentObserver.Value = _parent;
            }
        }

        private sealed class DiagnosticStats
        {
            public DiagnosticStats(string tableName, string operation)
            {
                Tags =
                [
                    new("table", tableName),
                    new("operation", operation)
                ];
            }

            public KeyValuePair<string, object>[] Tags { get; }

            private long _count;
            private long _rows;
            private long _totalElapsedMs;
            private long _maxElapsedMs;

            public void Record(long elapsedMs, long rows)
            {
                Interlocked.Increment(ref _count);
                Interlocked.Add(ref _rows, rows);
                Interlocked.Add(ref _totalElapsedMs, elapsedMs);

                long currentMax;
                do
                {
                    currentMax = Volatile.Read(ref _maxElapsedMs);
                    if (elapsedMs <= currentMax)
                        return;
                }
                while (Interlocked.CompareExchange(ref _maxElapsedMs, elapsedMs, currentMax) != currentMax);
            }

            public DatabaseDiagnosticSnapshot ToSnapshot(string tableName, string operation)
            {
                return new DatabaseDiagnosticSnapshot(
                    tableName,
                    operation,
                    Volatile.Read(ref _count),
                    Volatile.Read(ref _rows),
                    Volatile.Read(ref _totalElapsedMs),
                    Volatile.Read(ref _maxElapsedMs));
            }
        }
    }
}
