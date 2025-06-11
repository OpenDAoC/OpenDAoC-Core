using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using System.Threading.Tasks;
using DOL.Logging;
using Microsoft.AspNetCore.Http;
using OpenTelemetry.Metrics;

namespace DOL.GS.Metrics.Meters
{
    public class ApiResponseMeterProvider : IMeterProvider
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        
        // Dictionary to store histograms for API endpoints
        private static readonly Dictionary<string, Histogram<long>> ApiHistograms = new();
        
        // Store the meter for later use
        private static Meter _meter;
        
        public string MeterName => "GameServer.ApiMetrics";

        // Register the API Metrics
        public void Register(MeterProviderBuilder meterProviderBuilder)
        {
            meterProviderBuilder.AddMeter(MeterName);
            _meter = new Meter(MeterName);

            // Create a general histogram for all API endpoints
            var histogram = _meter.CreateHistogram<long>(
                "daoc.api.response.duration",
                unit: "ms",
                description: "Duration of API endpoint response time in milliseconds"
            );
            
            // Store the histogram for later use
            ApiHistograms["general"] = histogram;
        }

        /// <summary>
        /// Creates a middleware function that measures API response time
        /// </summary>
        /// <returns>A middleware function that can be used with ASP.NET Core</returns>
        public static Func<HttpContext, Func<Task>, Task> MeasureApiResponseTime()
        {
            return async (context, next) =>
            {
                string path = context.Request.Path;
                string method = context.Request.Method;
                string endpoint = $"{method}:{path}";
                
                // Start timing
                Stopwatch stopwatch = Stopwatch.StartNew();
                
                try
                {
                    // Execute the next middleware in the pipeline
                    await next();
                }
                finally
                {
                    stopwatch.Stop();
                    long elapsedMs = stopwatch.ElapsedMilliseconds;
                    
                    // Record the response time
                    RecordApiResponseTime(endpoint, elapsedMs, context.Response.StatusCode);
                    
                    // Log the response time if it's slow (over 500ms)
                    if (elapsedMs > 500 && log.IsWarnEnabled)
                    {
                        log.Warn($"Slow API response: {endpoint} took {elapsedMs}ms with status code {context.Response.StatusCode}");
                    }
                }
            };
        }

        /// <summary>
        /// Records the execution time for an API endpoint
        /// </summary>
        /// <param name="endpoint">The API endpoint path</param>
        /// <param name="elapsedMilliseconds">The time taken to process the request in milliseconds</param>
        /// <param name="statusCode">The HTTP status code of the response</param>
        public static void RecordApiResponseTime(string endpoint, long elapsedMilliseconds, int statusCode)
        {
            try
            {
                if (ApiHistograms.TryGetValue("general", out var histogram))
                {
                    // Record with tags for endpoint and status code
                    histogram.Record(elapsedMilliseconds, new KeyValuePair<string, object>[]
                    {
                        new("endpoint", endpoint),
                        new("status_code", statusCode)
                    });
                }
            }
            catch (Exception e)
            {
                log.Error($"Error recording API response time for {endpoint}", e);
            }
        }
    }
}
