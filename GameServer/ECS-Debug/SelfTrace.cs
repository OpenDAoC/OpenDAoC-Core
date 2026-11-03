using System;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DOL.Logging;
using Microsoft.Diagnostics.NETCore.Client;

namespace ECS.Debug
{
    /// <summary>
    /// Records an EventPipe trace of this server process into a .nettrace file, the same as dotnet-trace
    /// would, without needing the tool or shell access on the host. Open the file in PerfView or Visual Studio,
    /// or analyse it with TraceEvent.
    /// </summary>
    public static class SelfTrace
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public const int DefaultSeconds = 30;
        public const int MaxSeconds = 300;

        private const string RuntimeProvider = "Microsoft-Windows-DotNETRuntime";
        private const string SampleProfilerProvider = "Microsoft-DotNETCore-SampleProfiler";

        // ClrTraceEventParser.Keywords values.
        private const long GcKeyword = 0x1;
        private const long GcHandleKeyword = 0x2;
        private const long ContentionKeyword = 0x4000;
        private const long ExceptionKeyword = 0x8000;
        private const long ThreadingKeyword = 0x10000;
        private const long DefaultKeywords = 0x4C14FCCBD;

        private static int _running;

        public static IReadOnlyList<string> Modes { get; } = ["gc", "cpu", "contention"];

        public static bool IsRunning => Volatile.Read(ref _running) != 0;

        /// <summary>Starts a trace in the background. Returns the output path, or null when one is already running.</summary>
        /// <param name="mode">gc: GC events and allocation samples with stacks (dotnet-trace gc-verbose).
        /// cpu: sampled stacks of every thread (dotnet-trace cpu-sampling).
        /// contention: lock contention and thread pool events with stacks.</param>
        public static string Start(string mode, int seconds, Action<string> onComplete)
        {
            List<EventPipeProvider> providers = GetProviders(mode) ?? throw new ArgumentException($"Unknown trace mode '{mode}'.", nameof(mode));
            seconds = Math.Clamp(seconds, 1, MaxSeconds);

            if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
                return null;

            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"Trace_{mode}_{DateTime.Now.ToFileTime()}.nettrace");
            Task.Run(() => Run(providers, path, seconds, onComplete));
            return path;
        }

        private static List<EventPipeProvider> GetProviders(string mode)
        {
            return mode switch
            {
                "gc" => [new(RuntimeProvider, EventLevel.Verbose, GcKeyword | GcHandleKeyword | ExceptionKeyword)],
                "cpu" =>
                [
                    new(SampleProfilerProvider, EventLevel.Informational),
                    new(RuntimeProvider, EventLevel.Informational, DefaultKeywords)
                ],
                "contention" => [new(RuntimeProvider, EventLevel.Informational, ContentionKeyword | ThreadingKeyword)],
                _ => null
            };
        }

        private static async Task Run(List<EventPipeProvider> providers, string path, int seconds, Action<string> onComplete)
        {
            string result;

            try
            {
                DiagnosticsClient client = new(Environment.ProcessId);
                using EventPipeSession session = client.StartEventPipeSession(providers, requestRundown: true, circularBufferMB: 256);
                await using FileStream file = new(path, FileMode.Create, FileAccess.Write, FileShare.Read);
                Task copy = session.EventStream.CopyToAsync(file);

                await Task.Delay(TimeSpan.FromSeconds(seconds));
                // Stopping makes the runtime write the rundown (method names for the stacks) and end the stream.
                await session.StopAsync(CancellationToken.None);
                await copy;
                await file.FlushAsync();
                result = $"Trace written to {path} ({file.Length / 1024 / 1024.0:F1} MB).";

                if (log.IsInfoEnabled)
                    log.Info(result);
            }
            catch (Exception e)
            {
                result = $"Trace failed: {e.Message}";

                if (log.IsErrorEnabled)
                    log.Error($"Self trace to {path} failed.", e);
            }
            finally
            {
                Volatile.Write(ref _running, 0);
            }

            try
            {
                onComplete?.Invoke(result);
            }
            catch (Exception e)
            {
                if (log.IsWarnEnabled)
                    log.Warn("Self trace completion callback failed.", e);
            }
        }
    }
}
