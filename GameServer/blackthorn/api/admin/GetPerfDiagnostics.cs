using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using DOL.GS.API;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/admin/diagnostics/perf", "List performance diagnostics reports")]
    public class GetPerfDiagnostics : IAPIRouteHandler
    {
        private const int DefaultLimit = 20;
        private const int MaxLimit = 100;

        public async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!IsAuthorized(c))
            {
                c.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Unauthorized" });
                return;
            }

            int limit = ParseLimit(c.Request.Query["limit"], DefaultLimit, MaxLimit);
            string directory = AppDomain.CurrentDomain.BaseDirectory;
            List<object> reports = Directory.EnumerateFiles(directory, "Perf_*.jsonl", SearchOption.TopDirectoryOnly)
                .Select(path => new FileInfo(path))
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Take(limit)
                .Select(GetReportInfo)
                .Where(report => report != null)
                .Select(report => new
                {
                    fileName = report.FileName,
                    sizeBytes = report.SizeBytes,
                    createdUtc = report.CreatedUtc,
                    lastWriteUtc = report.LastWriteUtc,
                    recordCount = report.RecordCount,
                    sampleCount = report.SampleCount,
                    startedUtc = report.StartedUtc,
                    endedUtc = report.EndedUtc,
                    durationSeconds = report.DurationSeconds,
                    hasSummary = report.HasSummary
                })
                .Cast<object>()
                .ToList();

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                directory,
                reports
            });
        }

        private static PerfReportInfo GetReportInfo(FileInfo file)
        {
            try
            {
                PerfReportInfo report = new()
                {
                    FileName = file.Name,
                    SizeBytes = file.Length,
                    CreatedUtc = file.CreationTimeUtc,
                    LastWriteUtc = file.LastWriteTimeUtc
                };

                foreach (string line in File.ReadLines(file.FullName))
                {
                    if (string.IsNullOrWhiteSpace(line))
                        continue;

                    report.RecordCount++;

                    if (line.Contains("\"type\":\"sample\"", StringComparison.OrdinalIgnoreCase))
                    {
                        report.SampleCount++;
                        continue;
                    }

                    try
                    {
                        using JsonDocument document = JsonDocument.Parse(line);
                        JsonElement root = document.RootElement;
                        if (!root.TryGetProperty("type", out JsonElement typeElement))
                            continue;

                        string type = typeElement.GetString();
                        if (string.Equals(type, "sample", StringComparison.OrdinalIgnoreCase))
                        {
                            report.SampleCount++;
                        }
                        else if (string.Equals(type, "session_start", StringComparison.OrdinalIgnoreCase))
                        {
                            if (root.TryGetProperty("utcStart", out JsonElement utcStartElement) &&
                                utcStartElement.TryGetDateTime(out DateTime startedUtc))
                                report.StartedUtc = startedUtc;
                        }
                        else if (string.Equals(type, "session_summary", StringComparison.OrdinalIgnoreCase))
                        {
                            report.HasSummary = true;

                            if (root.TryGetProperty("utcEnd", out JsonElement utcEndElement) &&
                                utcEndElement.TryGetDateTime(out DateTime endedUtc))
                                report.EndedUtc = endedUtc;

                            if (root.TryGetProperty("durationSeconds", out JsonElement durationElement) &&
                                durationElement.TryGetDouble(out double durationSeconds))
                                report.DurationSeconds = durationSeconds;
                        }
                    }
                    catch (JsonException)
                    {
                        report.InvalidRecordCount++;
                    }
                }

                return report;
            }
            catch
            {
                return null;
            }
        }

        internal static bool IsAuthorized(HttpContext c)
        {
            return !string.IsNullOrEmpty(ServerProperties.Properties.BTAPI_KEY) &&
                string.Equals(c.Request.Headers["BTAPI_KEY"], ServerProperties.Properties.BTAPI_KEY, StringComparison.Ordinal);
        }

        internal static bool IsValidPerfFileName(string fileName)
        {
            return !string.IsNullOrWhiteSpace(fileName) &&
                fileName.StartsWith("Perf_", StringComparison.OrdinalIgnoreCase) &&
                fileName.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal);
        }

        private static int ParseLimit(string value, int fallback, int max)
        {
            if (!int.TryParse(value, out int parsed) || parsed < 1)
                return fallback;

            return Math.Min(parsed, max);
        }

        private sealed class PerfReportInfo
        {
            public string FileName { get; init; }
            public long SizeBytes { get; init; }
            public DateTime CreatedUtc { get; init; }
            public DateTime LastWriteUtc { get; init; }
            public int RecordCount { get; set; }
            public int InvalidRecordCount { get; set; }
            public int SampleCount { get; set; }
            public DateTime? StartedUtc { get; set; }
            public DateTime? EndedUtc { get; set; }
            public double? DurationSeconds { get; set; }
            public bool HasSummary { get; set; }
        }
    }

    [APIRoute(APIMethod.GET, "/admin/diagnostics/perf/{fileName}", "Get a performance diagnostics report")]
    public class GetPerfDiagnosticsReport : IAPIRouteHandler
    {
        private const int MaxRecords = 10000;

        public async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!GetPerfDiagnostics.IsAuthorized(c))
            {
                c.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Unauthorized" });
                return;
            }

            string fileName = c.Request.RouteValues["fileName"]?.ToString();
            if (!GetPerfDiagnostics.IsValidPerfFileName(fileName))
            {
                c.Response.StatusCode = StatusCodes.Status400BadRequest;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid diagnostics file name" });
                return;
            }

            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName);
            if (!File.Exists(path))
            {
                c.Response.StatusCode = StatusCodes.Status404NotFound;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Diagnostics report not found" });
                return;
            }

            FileInfo file = new(path);
            List<object> records = new();
            int invalidRecordCount = 0;
            int skippedRecordCount = 0;

            foreach (string line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                if (records.Count >= MaxRecords)
                {
                    skippedRecordCount++;
                    continue;
                }

                try
                {
                    records.Add(JsonSerializer.Deserialize<object>(line));
                }
                catch (JsonException)
                {
                    invalidRecordCount++;
                    records.Add(new
                    {
                        type = "invalid",
                        raw = line
                    });
                }
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                report = new
                {
                    fileName = file.Name,
                    sizeBytes = file.Length,
                    createdUtc = file.CreationTimeUtc,
                    lastWriteUtc = file.LastWriteTimeUtc,
                    invalidRecordCount,
                    skippedRecordCount,
                    records
                }
            });
        }
    }
}
