using System;
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using ECS.Debug;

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
