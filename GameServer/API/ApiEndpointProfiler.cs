using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DOL.Database.Diagnostics;
using DOL.GS.Metrics.Meters;
using DOL.GS.ServerProperties;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DOL.GS.API
{
    /// <summary>
    /// Collects bounded, route-template based API cost statistics. The ambient scope follows
    /// async continuations so database and game-service work can be attributed to its caller.
    /// </summary>
    public static class ApiEndpointProfiler
    {
        private static readonly long[] LatencyUpperBoundsMicroseconds =
        [
            500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000,
            250_000, 500_000, 1_000_000, 2_500_000, 5_000_000, 10_000_000
        ];

        private static readonly AsyncLocal<ApiEndpointAttribution> CurrentAttribution = new();
        private static readonly ConcurrentDictionary<EndpointKey, ApiEndpointAttribution> EndpointAttributionsById = new();
        private static long _startedUtcTicks = DateTime.UtcNow.Ticks;

        public static bool IsEnabled => Volatile.Read(ref Properties.API_COST_PROFILING_ENABLED);

        public static Func<HttpContext, Func<Task>, Task> MeasureApiRequest()
        {
            return static (context, next) => IsEnabled && !ShouldSkipRequest(context)
                ? MeasureApiRequestCore(context, next)
                : next();
        }

        private static async Task MeasureApiRequestCore(HttpContext context, Func<Task> next)
        {
            RouteEndpoint routeEndpoint = context.GetEndpoint() as RouteEndpoint;
            string route = NormalizeRoute(routeEndpoint?.RoutePattern.RawText);
            string method = context.Request.Method ?? "UNKNOWN";
            ApiEndpointAttribution attribution = GetOrCreateAttribution(method, route);
            ApiEndpointAttribution previous = CurrentAttribution.Value;
            CurrentAttribution.Value = attribution;
            IDisposable databaseScope = DatabaseDiagnostics.BeginScope(attribution.DatabaseObserver);

            Stream originalBody = context.Response.Body;
            var countingBody = new CountingWriteStream(originalBody);
            context.Response.Body = countingBody;
            long startedTimestamp = Stopwatch.GetTimestamp();

            try
            {
                await next();
            }
            finally
            {
                double elapsedMs = Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds;
                context.Response.Body = originalBody;
                databaseScope.Dispose();
                CurrentAttribution.Value = previous;

                attribution.Stats.RecordRequest(elapsedMs, context.Response.StatusCode, countingBody.BytesWritten);
                ApiResponseMeterProvider.RecordApiResponse(
                    attribution.Method,
                    attribution.Route,
                    elapsedMs,
                    context.Response.StatusCode,
                    countingBody.BytesWritten);
            }
        }

        internal static ApiEndpointAttribution CaptureCurrentAttribution()
        {
            if (!IsEnabled)
                return null;

            return CurrentAttribution.Value;
        }

        internal static IDisposable RestoreAttribution(ApiEndpointAttribution attribution)
        {
            if (attribution == null)
                return EmptyScope.Instance;

            ApiEndpointAttribution previous = CurrentAttribution.Value;
            CurrentAttribution.Value = attribution;
            return new AttributionScope(previous, DatabaseDiagnostics.BeginScope(attribution.DatabaseObserver));
        }

        internal static void RecordGameServiceWork(
            ApiEndpointAttribution attribution,
            string serviceName,
            double elapsedMs,
            double queueElapsedMs)
        {
            attribution?.Stats.RecordGameService(serviceName, elapsedMs, queueElapsedMs);
        }

        public static ApiCostReport GetReport()
        {
            DateTime generatedUtc = DateTime.UtcNow;
            DateTime startedUtc = new(Volatile.Read(ref _startedUtcTicks), DateTimeKind.Utc);
            List<ApiEndpointCostSnapshot> endpoints = EndpointAttributionsById.Values
                .Select(static attribution => attribution.Stats.ToSnapshot())
                .OrderByDescending(static snapshot => snapshot.TotalMs)
                .ToList();

            return new ApiCostReport(
                startedUtc,
                generatedUtc,
                Math.Max((generatedUtc - startedUtc).TotalSeconds, 0),
                endpoints,
                endpoints.OrderByDescending(static endpoint => endpoint.TotalMs).Take(20).ToList(),
                endpoints.OrderByDescending(static endpoint => endpoint.P95Ms).Take(20).ToList(),
                endpoints.Where(static endpoint => endpoint.DatabaseCallCount > 0).OrderByDescending(static endpoint => endpoint.DatabaseTotalMs).Take(20).ToList(),
                endpoints.Where(static endpoint => endpoint.DatabaseCallCount > 0).OrderByDescending(static endpoint => endpoint.DatabaseCallsPerRequest).Take(20).ToList(),
                endpoints.Where(static endpoint => endpoint.DatabaseCallCount > 0).OrderByDescending(static endpoint => endpoint.DatabaseMsPerRequest).Take(20).ToList(),
                endpoints.Where(static endpoint => endpoint.GameServiceActionCount > 0).OrderByDescending(static endpoint => endpoint.GameServiceTotalMs).Take(20).ToList(),
                endpoints.Where(static endpoint => endpoint.GameServiceActionCount > 0).OrderByDescending(static endpoint => endpoint.GameServiceQueueMs).Take(20).ToList(),
                endpoints.OrderByDescending(static endpoint => endpoint.TotalResponseBytes).Take(20).ToList(),
                endpoints.OrderByDescending(static endpoint => endpoint.AverageResponseBytes).Take(20).ToList(),
                endpoints.Where(static endpoint => endpoint.ServerErrorCount > 0).OrderByDescending(static endpoint => endpoint.ServerErrorCount).Take(20).ToList());
        }

        public static void Reset()
        {
            EndpointAttributionsById.Clear();
            Volatile.Write(ref _startedUtcTicks, DateTime.UtcNow.Ticks);
        }

        private static ApiEndpointAttribution GetOrCreateAttribution(string method, string route)
        {
            EndpointKey endpointId = new(method, route);
            return EndpointAttributionsById.GetOrAdd(
                endpointId,
                static key => new ApiEndpointAttribution(key.Method, key.Route, new EndpointStats(key.Method, key.Route)));
        }

        private static bool ShouldSkipRequest(HttpContext context)
        {
            // A SignalR hub request remains open for the life of the connection. Treating it as
            // an API operation keeps attribution state alive for minutes and reports connection
            // lifetime as handler latency. The short-lived negotiate endpoint remains profiled.
            return string.Equals(context.Request.Path.Value, "/launcherhub", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeRoute(string route)
        {
            if (string.IsNullOrWhiteSpace(route))
                return "<unmatched>";

            return route.StartsWith('/') ? route : "/" + route;
        }

        private readonly record struct EndpointKey(string Method, string Route);

        internal sealed class ApiEndpointAttribution
        {
            internal ApiEndpointAttribution(string method, string route, EndpointStats stats)
            {
                Method = method;
                Route = route;
                Stats = stats;
                DatabaseObserver = stats.RecordDatabase;
            }

            internal string Method { get; }
            internal string Route { get; }
            internal EndpointStats Stats { get; }
            internal Action<DatabaseDiagnosticEvent> DatabaseObserver { get; }
        }

        internal sealed class EndpointStats
        {
            private readonly string _method;
            private readonly string _route;
            private readonly long[] _latencyBuckets = new long[LatencyUpperBoundsMicroseconds.Length + 1];
            private readonly ConcurrentDictionary<string, DatabaseStats> _databaseStats = new(StringComparer.OrdinalIgnoreCase);
            private readonly ConcurrentDictionary<string, GameServiceStats> _gameServiceStats = new(StringComparer.OrdinalIgnoreCase);
            private long _requestCount;
            private long _totalMicroseconds;
            private long _maxMicroseconds;
            private long _clientErrorCount;
            private long _serverErrorCount;
            private long _totalResponseBytes;
            private long _databaseCount;
            private long _databaseRows;
            private long _databaseTotalMs;
            private long _gameServiceCount;
            private long _gameServiceTotalMicroseconds;
            private long _gameServiceQueueMicroseconds;

            internal EndpointStats(string method, string route)
            {
                _method = method;
                _route = route;
            }

            internal void RecordRequest(double elapsedMs, int statusCode, long responseBytes)
            {
                long elapsedMicroseconds = Math.Max((long) Math.Round(elapsedMs * 1000), 0);
                Interlocked.Increment(ref _requestCount);
                Interlocked.Add(ref _totalMicroseconds, elapsedMicroseconds);
                SetMax(ref _maxMicroseconds, elapsedMicroseconds);
                Interlocked.Add(ref _totalResponseBytes, Math.Max(responseBytes, 0));

                if (statusCode >= 500)
                    Interlocked.Increment(ref _serverErrorCount);
                else if (statusCode >= 400)
                    Interlocked.Increment(ref _clientErrorCount);

                int bucketIndex = 0;
                while (bucketIndex < LatencyUpperBoundsMicroseconds.Length && elapsedMicroseconds > LatencyUpperBoundsMicroseconds[bucketIndex])
                    bucketIndex++;
                Interlocked.Increment(ref _latencyBuckets[bucketIndex]);
            }

            internal void RecordDatabase(DatabaseDiagnosticEvent operation)
            {
                Interlocked.Increment(ref _databaseCount);
                Interlocked.Add(ref _databaseRows, operation.Rows);
                Interlocked.Add(ref _databaseTotalMs, operation.ElapsedMs);

                string key = operation.TableName + " " + operation.Operation;
                DatabaseStats stats = _databaseStats.GetOrAdd(key, _ => new DatabaseStats(operation.TableName, operation.Operation));
                stats.Record(operation.ElapsedMs, operation.Rows);
            }

            internal void RecordGameService(string serviceName, double elapsedMs, double queueElapsedMs)
            {
                long elapsedMicroseconds = Math.Max((long) Math.Round(elapsedMs * 1000), 0);
                long queueMicroseconds = Math.Max((long) Math.Round(queueElapsedMs * 1000), 0);
                Interlocked.Increment(ref _gameServiceCount);
                Interlocked.Add(ref _gameServiceTotalMicroseconds, elapsedMicroseconds);
                Interlocked.Add(ref _gameServiceQueueMicroseconds, queueMicroseconds);

                serviceName = string.IsNullOrWhiteSpace(serviceName) ? "<unknown>" : serviceName;
                GameServiceStats stats = _gameServiceStats.GetOrAdd(serviceName, static name => new GameServiceStats(name));
                stats.Record(elapsedMicroseconds, queueMicroseconds);
            }

            internal ApiEndpointCostSnapshot ToSnapshot()
            {
                long requestCount = Volatile.Read(ref _requestCount);
                long totalMicroseconds = Volatile.Read(ref _totalMicroseconds);
                long responseBytes = Volatile.Read(ref _totalResponseBytes);
                long databaseCount = Volatile.Read(ref _databaseCount);
                long databaseRows = Volatile.Read(ref _databaseRows);
                long databaseTotalMs = Volatile.Read(ref _databaseTotalMs);
                long gameServiceCount = Volatile.Read(ref _gameServiceCount);
                long gameServiceTotalMicroseconds = Volatile.Read(ref _gameServiceTotalMicroseconds);
                long gameServiceQueueMicroseconds = Volatile.Read(ref _gameServiceQueueMicroseconds);

                List<ApiDatabaseCostSnapshot> topDatabaseOperations = _databaseStats.Values
                    .Select(static stats => stats.ToSnapshot())
                    .OrderByDescending(static stats => stats.TotalMs)
                    .Take(10)
                    .ToList();
                List<ApiGameServiceCostSnapshot> topGameServices = _gameServiceStats.Values
                    .Select(static stats => stats.ToSnapshot())
                    .OrderByDescending(static stats => stats.TotalMs)
                    .Take(10)
                    .ToList();

                return new ApiEndpointCostSnapshot(
                    _method,
                    _route,
                    requestCount,
                    RoundMs(totalMicroseconds),
                    requestCount == 0 ? 0 : RoundMs(totalMicroseconds / requestCount),
                    RoundMs(Volatile.Read(ref _maxMicroseconds)),
                    PercentileMs(0.50, requestCount),
                    PercentileMs(0.95, requestCount),
                    PercentileMs(0.99, requestCount),
                    Volatile.Read(ref _clientErrorCount),
                    Volatile.Read(ref _serverErrorCount),
                    responseBytes,
                    requestCount == 0 ? 0 : Math.Round(responseBytes / (double) requestCount, 1),
                    databaseCount,
                    databaseRows,
                    databaseTotalMs,
                    requestCount == 0 ? 0 : Math.Round(databaseCount / (double) requestCount, 3),
                    requestCount == 0 ? 0 : Math.Round(databaseTotalMs / (double) requestCount, 3),
                    gameServiceCount,
                    RoundMs(gameServiceTotalMicroseconds),
                    RoundMs(gameServiceQueueMicroseconds),
                    topDatabaseOperations,
                    topGameServices);
            }

            private double PercentileMs(double percentile, long requestCount)
            {
                if (requestCount <= 0)
                    return 0;

                long target = (long) Math.Ceiling(requestCount * percentile);
                long cumulative = 0;
                for (int i = 0; i < _latencyBuckets.Length; i++)
                {
                    cumulative += Volatile.Read(ref _latencyBuckets[i]);
                    if (cumulative < target)
                        continue;

                    if (i >= LatencyUpperBoundsMicroseconds.Length)
                        return 10_000;

                    return LatencyUpperBoundsMicroseconds[i] / 1000.0;
                }

                return 0;
            }
        }

        private sealed class DatabaseStats
        {
            private readonly string _table;
            private readonly string _operation;
            private long _count;
            private long _rows;
            private long _totalMs;

            internal DatabaseStats(string table, string operation)
            {
                _table = table;
                _operation = operation;
            }

            internal void Record(long elapsedMs, long rows)
            {
                Interlocked.Increment(ref _count);
                Interlocked.Add(ref _rows, rows);
                Interlocked.Add(ref _totalMs, elapsedMs);
            }

            internal ApiDatabaseCostSnapshot ToSnapshot()
            {
                long count = Volatile.Read(ref _count);
                long totalMs = Volatile.Read(ref _totalMs);
                return new ApiDatabaseCostSnapshot(
                    _table,
                    _operation,
                    count,
                    Volatile.Read(ref _rows),
                    totalMs,
                    count == 0 ? 0 : Math.Round(totalMs / (double) count, 3));
            }
        }

        private sealed class GameServiceStats
        {
            private readonly string _service;
            private long _count;
            private long _totalMicroseconds;
            private long _queueMicroseconds;

            internal GameServiceStats(string service)
            {
                _service = service;
            }

            internal void Record(long elapsedMicroseconds, long queueMicroseconds)
            {
                Interlocked.Increment(ref _count);
                Interlocked.Add(ref _totalMicroseconds, elapsedMicroseconds);
                Interlocked.Add(ref _queueMicroseconds, queueMicroseconds);
            }

            internal ApiGameServiceCostSnapshot ToSnapshot()
            {
                return new ApiGameServiceCostSnapshot(
                    _service,
                    Volatile.Read(ref _count),
                    RoundMs(Volatile.Read(ref _totalMicroseconds)),
                    RoundMs(Volatile.Read(ref _queueMicroseconds)));
            }
        }

        private sealed class AttributionScope : IDisposable
        {
            private readonly ApiEndpointAttribution _previous;
            private readonly IDisposable _databaseScope;

            internal AttributionScope(ApiEndpointAttribution previous, IDisposable databaseScope)
            {
                _previous = previous;
                _databaseScope = databaseScope;
            }

            public void Dispose()
            {
                _databaseScope.Dispose();
                CurrentAttribution.Value = _previous;
            }
        }

        private sealed class EmptyScope : IDisposable
        {
            internal static readonly EmptyScope Instance = new();
            public void Dispose() { }
        }

        private sealed class CountingWriteStream : Stream
        {
            private readonly Stream _inner;
            private long _bytesWritten;

            internal CountingWriteStream(Stream inner)
            {
                _inner = inner;
            }

            internal long BytesWritten => Volatile.Read(ref _bytesWritten);
            public override bool CanRead => _inner.CanRead;
            public override bool CanSeek => _inner.CanSeek;
            public override bool CanWrite => _inner.CanWrite;
            public override long Length => _inner.Length;
            public override long Position { get => _inner.Position; set => _inner.Position = value; }
            public override void Flush() => _inner.Flush();
            public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);
            public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
            public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
            public override void SetLength(long value) => _inner.SetLength(value);

            public override void Write(byte[] buffer, int offset, int count)
            {
                _inner.Write(buffer, offset, count);
                Interlocked.Add(ref _bytesWritten, count);
            }

            public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                await _inner.WriteAsync(buffer, offset, count, cancellationToken);
                Interlocked.Add(ref _bytesWritten, count);
            }

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                _inner.Write(buffer);
                Interlocked.Add(ref _bytesWritten, buffer.Length);
            }

            public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            {
                await _inner.WriteAsync(buffer, cancellationToken);
                Interlocked.Add(ref _bytesWritten, buffer.Length);
            }
        }

        private static void SetMax(ref long target, long value)
        {
            long current;
            do
            {
                current = Volatile.Read(ref target);
                if (value <= current)
                    return;
            }
            while (Interlocked.CompareExchange(ref target, value, current) != current);
        }

        private static double RoundMs(long microseconds)
        {
            return Math.Round(microseconds / 1000.0, 3);
        }
    }

    public sealed record ApiCostReport(
        DateTime StartedUtc,
        DateTime GeneratedUtc,
        double DurationSeconds,
        IReadOnlyList<ApiEndpointCostSnapshot> Endpoints,
        IReadOnlyList<ApiEndpointCostSnapshot> TopByTotalMs,
        IReadOnlyList<ApiEndpointCostSnapshot> TopByP95Ms,
        IReadOnlyList<ApiEndpointCostSnapshot> TopByDatabaseMs,
        IReadOnlyList<ApiEndpointCostSnapshot> TopByDatabaseCallsPerRequest,
        IReadOnlyList<ApiEndpointCostSnapshot> TopByDatabaseMsPerRequest,
        IReadOnlyList<ApiEndpointCostSnapshot> TopByGameServiceMs,
        IReadOnlyList<ApiEndpointCostSnapshot> TopByGameServiceQueueMs,
        IReadOnlyList<ApiEndpointCostSnapshot> TopByResponseBytes,
        IReadOnlyList<ApiEndpointCostSnapshot> TopByAverageResponseBytes,
        IReadOnlyList<ApiEndpointCostSnapshot> TopByServerErrors);

    public sealed record ApiEndpointCostSnapshot(
        string Method,
        string Route,
        long RequestCount,
        double TotalMs,
        double AverageMs,
        double MaxMs,
        double P50Ms,
        double P95Ms,
        double P99Ms,
        long ClientErrorCount,
        long ServerErrorCount,
        long TotalResponseBytes,
        double AverageResponseBytes,
        long DatabaseCallCount,
        long DatabaseRows,
        long DatabaseTotalMs,
        double DatabaseCallsPerRequest,
        double DatabaseMsPerRequest,
        long GameServiceActionCount,
        double GameServiceTotalMs,
        double GameServiceQueueMs,
        IReadOnlyList<ApiDatabaseCostSnapshot> TopDatabaseOperations,
        IReadOnlyList<ApiGameServiceCostSnapshot> TopGameServices);

    public sealed record ApiDatabaseCostSnapshot(
        string Table,
        string Operation,
        long Count,
        long Rows,
        long TotalMs,
        double AverageMs);

    public sealed record ApiGameServiceCostSnapshot(
        string Service,
        long Count,
        double TotalMs,
        double QueueMs);
}
