using System;
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using ECS.Debug;
using Microsoft.AspNetCore.Http;

namespace Blackthorn.Bots.Tests;

[Collection("bot-server")]
public sealed class BotPerfCounterTests
{
    [Fact]
    public void OverlappingWorkerSamplesKeepIndependentDurationsForTheSameCounter()
    {
        using CounterSession session = new();
        long now = Diagnostics.BeginPerfCounter();
        Assert.True(now > 0);
        Parallel.Invoke(
            () => Diagnostics.EndPerfCounter(session.Id, now - 40 * Stopwatch.Frequency),
            () => Diagnostics.EndPerfCounter(session.Id, now - 20 * Stopwatch.Frequency));
        Drain();
        object stat = session.SessionStats[session.Id]!;
        Assert.Equal(2, Value<long>(stat, "Count"));
        Assert.InRange(Value<double>(stat, "TotalMs"), 60_000, 65_000);
        Assert.InRange(Value<double>(stat, "MaxMs"), 40_000, 45_000);
        Assert.Equal(2, Value<long>(session.SampleStats[session.Id]!, "Count"));
    }

    [Fact]
    public void DisabledOrPreviousSessionSamplesDoNotEnterANewReport()
    {
        using CounterSession session = new();
        long started = Diagnostics.BeginPerfCounter();
        Field("_perfCountersEnabled").SetValue(null, false);
        Assert.Equal(0, Diagnostics.BeginPerfCounter());
        Diagnostics.EndPerfCounter(session.Id, started);
        Field("_perfCountersEnabled").SetValue(null, true);
        Field("_perfSessionStartTimestamp").SetValue(null, started + Stopwatch.Frequency);
        Diagnostics.EndPerfCounter(session.Id, started);
        Diagnostics.EndPerfCounter(session.Id, 0);
        Drain();
        Assert.False(session.SessionStats.Contains(session.Id));
        Assert.False(session.SampleStats.Contains(session.Id));
    }

    [Fact]
    public void DisabledWorkerCountersHaveNoSteadyStateAllocation()
    {
        using CounterSession session = new();
        Field("_perfCountersEnabled").SetValue(null, false);
        for (int i = 0; i < 100; i++) Diagnostics.EndPerfCounter(session.Id, Diagnostics.BeginPerfCounter());
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++) Diagnostics.EndPerfCounter(session.Id, Diagnostics.BeginPerfCounter());
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated);
    }

    [Fact]
    public void CountersReportWhatTheirThreadAllocatedWhileTheyRan()
    {
        using CounterSession session = new();
        string inner = session.Id + "-inner";
        try
        {
            // A counter begun and never ended (an exception) must not take the next counters' bytes.
            Diagnostics.BeginPerfCounter();
            long outerStarted = Diagnostics.BeginPerfCounter();
            long innerStarted = Diagnostics.BeginPerfCounter();
            GC.KeepAlive(new byte[100_000]);
            Diagnostics.EndPerfCounter(inner, innerStarted);
            GC.KeepAlive(new byte[50_000]);
            Diagnostics.EndPerfCounter(session.Id, outerStarted);
            Drain();

            Assert.InRange(Value<long?>(session.SessionStats[inner]!, "AllocatedBytes")!.Value, 100_000, 110_000);
            Assert.InRange(Value<long?>(session.SessionStats[session.Id]!, "AllocatedBytes")!.Value, 150_000, 165_000);
        }
        finally
        {
            session.SessionStats.Remove(inner);
            session.SampleStats.Remove(inner);
        }
    }

    [Fact]
    public void CountersWithoutAKnownStartReportNoAllocation()
    {
        using CounterSession session = new();
        Diagnostics.EndPerfCounter(session.Id, Diagnostics.BeginPerfCounter() - Stopwatch.Frequency);
        Drain();
        Assert.Null(session.SessionStats[session.Id]!.GetType().GetProperty("AllocatedBytes")!.GetValue(session.SessionStats[session.Id]));
    }

    [Fact]
    public async Task ApiReplyBytesAreCountedAndTheBodyIsPutBack()
    {
        Microsoft.AspNetCore.Http.DefaultHttpContext context = new();
        System.IO.MemoryStream body = new();
        context.Response.Body = body;
        var original = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>();

        ResponseByteCounter counter = ResponseByteCounter.Attach(context);
        await Microsoft.AspNetCore.Http.HttpResponseJsonExtensions.WriteAsJsonAsync(context.Response, new { success = true, quests = new[] { 1, 2, 3 } });
        await context.Response.WriteAsync("!");
        await counter.DetachAsync();

        Assert.True(body.Length > 20);
        Assert.Equal(body.Length, counter.Bytes);
        Assert.Same(original, context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>());
    }

    [Fact]
    public void SamplesDescribeTheThreadPoolAndTheLastCollections()
    {
        GC.Collect(0);
        MethodInfo gcDetail = typeof(Diagnostics).GetMethod("GetGcDetail", BindingFlags.NonPublic | BindingFlags.Static)!;
        MethodInfo threadPool = typeof(Diagnostics).GetMethod("GetThreadPoolSample", BindingFlags.NonPublic | BindingFlags.Static)!;

        string gc = System.Text.Json.JsonSerializer.Serialize(gcDetail.Invoke(null, [GC.GetGCMemoryInfo()]));
        string pool = System.Text.Json.JsonSerializer.Serialize(threadPool.Invoke(null, [1000.0]));

        Assert.Contains("\"lastEphemeral\":{", gc);
        Assert.Contains("\"promotedBytes\"", gc);
        Assert.Contains("\"gen\":\"loh\"", gc);
        Assert.Contains("\"queueDelayMs\"", pool);
        Assert.Contains("\"threads\"", pool);
    }

    private static void Drain() => typeof(Diagnostics).GetMethod("DrainPendingCounterSamples", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
    private static FieldInfo Field(string name) => typeof(Diagnostics).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!;
    private static T Value<T>(object value, string property) => (T)value.GetType().GetProperty(property)!.GetValue(value)!;

    private sealed class CounterSession : IDisposable
    {
        private readonly object _enabled = Field("_perfCountersEnabled").GetValue(null)!;
        private readonly object _initialized = Field("_perfOutputStreamInitialized").GetValue(null)!;
        private readonly object _started = Field("_perfSessionStartTimestamp").GetValue(null)!;
        internal readonly string Id = "worker-test-" + Guid.NewGuid().ToString("N");
        internal readonly IDictionary SessionStats = (IDictionary)Field("_perfSessionCounterStats").GetValue(null)!;
        internal readonly IDictionary SampleStats = (IDictionary)Field("_perfSampleCounterStats").GetValue(null)!;

        internal CounterSession()
        {
            // Test the collector without opening a diagnostics file or starting a game loop.
            Field("_perfOutputStreamInitialized").SetValue(null, true);
            Field("_perfSessionStartTimestamp").SetValue(null, 1L);
            Field("_perfCountersEnabled").SetValue(null, true);
        }
        public void Dispose()
        {
            Field("_perfCountersEnabled").SetValue(null, false);
            SessionStats.Remove(Id); SampleStats.Remove(Id);
            Field("_perfSessionStartTimestamp").SetValue(null, _started);
            Field("_perfOutputStreamInitialized").SetValue(null, _initialized);
            Field("_perfCountersEnabled").SetValue(null, _enabled);
        }
    }
}
