using System;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using DOL.Logging;
using OpenTelemetry.Metrics;

namespace DOL.GS.Metrics.Meters
{
    public class ApiResponseMeterProvider : IMeterProvider
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        
        private static Meter _meter;
        private static Histogram<double> _durationHistogram;
        private static Histogram<long> _responseSizeHistogram;
        private static Counter<long> _requestCounter;
        
        public string MeterName => "GameServer.ApiMetrics";

        // Register the API Metrics
        public void Register(MeterProviderBuilder meterProviderBuilder)
        {
            meterProviderBuilder.AddMeter(MeterName);
            _meter = new Meter(MeterName);

            _durationHistogram = _meter.CreateHistogram<double>(
                "daoc.api.response.duration",
                unit: "ms",
                description: "Duration of API endpoint response time in milliseconds"
            );
            _responseSizeHistogram = _meter.CreateHistogram<long>(
                "daoc.api.response.size",
                unit: "By",
                description: "API response body size in bytes");
            _requestCounter = _meter.CreateCounter<long>(
                "daoc.api.request.count",
                description: "Number of API requests by stable route template and status code");
        }

        /// <summary>
        /// Records the execution time for an API endpoint
        /// </summary>
        /// <param name="method">The HTTP method</param>
        /// <param name="route">The stable API route template</param>
        /// <param name="elapsedMilliseconds">The time taken to process the request in milliseconds</param>
        /// <param name="statusCode">The HTTP status code of the response</param>
        /// <param name="responseBytes">The response body size in bytes</param>
        public static void RecordApiResponse(string method, string route, double elapsedMilliseconds, int statusCode, long responseBytes)
        {
            try
            {
                TagList tags = default;
                tags.Add("method", method);
                tags.Add("route", route);
                tags.Add("status_code", statusCode);
                _durationHistogram?.Record(elapsedMilliseconds, tags);
                _responseSizeHistogram?.Record(Math.Max(responseBytes, 0), tags);
                _requestCounter?.Add(1, tags);

                if (elapsedMilliseconds > 500 && log.IsWarnEnabled)
                    log.Warn($"Slow API response: {method} {route} took {elapsedMilliseconds:F1}ms with status code {statusCode}");
            }
            catch (Exception e)
            {
                log.Error($"Error recording API response metrics for {method} {route}", e);
            }
        }
    }
}
