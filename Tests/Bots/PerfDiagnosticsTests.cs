using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ECS.Debug;

namespace Blackthorn.Bots.Tests;

[Collection("bot-server")]
public sealed class PerfDiagnosticsTests
{
    [Fact]
    public void HistogramPercentilesUseEveryValueNotJustTheFirstOnes()
    {
        PerfHistogram histogram = new();

        // The old percentile list kept only the first 10000 values, so a capture that got slower
        // later still reported its early p99.
        for (int i = 0; i < 20_000; i++)
            histogram.Record(1);
        for (int i = 0; i < 20_000; i++)
            histogram.Record(100);

        Assert.Equal(40_000, histogram.Count);
        Assert.InRange(histogram.GetPercentile(0.99), 100 * 0.95, 100);
        Assert.InRange(histogram.GetPercentile(0.25), 1 * 0.95, 1 * 1.05);
    }

    [Fact]
    public void HistogramPercentilesStayWithinBucketError()
    {
        PerfHistogram histogram = new();
        List<double> values = new();
        Random random = new(1234);

        for (int i = 0; i < 50_000; i++)
        {
            double value = Math.Exp(random.NextDouble() * 12 - 6); // ~0.0025ms .. ~400ms
            values.Add(value);
            histogram.Record(value);
        }

        values.Sort();

        foreach (double quantile in new[] { 0.5, 0.95, 0.99 })
        {
            double exact = values[(int) Math.Ceiling(quantile * values.Count) - 1];
            Assert.InRange(histogram.GetPercentile(quantile), exact * 0.99, exact * 1.05);
        }

        Assert.Equal(values[^1], histogram.MaxMs);
        histogram.Reset();
        Assert.Equal(0, histogram.Count);
        Assert.Equal(0, histogram.GetPercentile(0.99));
    }

    [Fact]
    public void TickRecorderAttributesTimeAndAllocationToSteps()
    {
        string[] previousSteps = TickRecorder.StepNames.ToArray();
        bool previousEnabled = TickRecorder.FlightRecorderEnabled;

        try
        {
            TickRecorder.FlightRecorderEnabled = false;
            TickRecorder.SetSteps(["Allocates", "Sleeps", "Workers"]);
            TickRecorder.GetSampleStepAllocationsAndReset();

            TickRecorder.BeginTick();
            TickRecorder.BeginStep(0);
            GC.KeepAlive(new byte[200_000]);
            TickRecorder.EndStep(0);
            TickRecorder.BeginStep(1);
            Thread.Sleep(5);
            TickRecorder.EndStep(1);
            TickRecorder.BeginStep(2);
            TickRecorder.AddWorkerAllocatedBytes(50_000);
            TickRecorder.EndStep(2);
            TickRecorder.EndTick();

            Dictionary<string, long> allocations = TickRecorder.GetSampleStepAllocationsAndReset().ToDictionary(a => a.Step, a => a.Bytes);
            Assert.InRange(allocations["Allocates"], 200_000, 300_000);
            Assert.InRange(allocations["Workers"], 50_000, 60_000);
            Assert.Equal("Allocates", TickRecorder.GetSessionStepAllocations()[0].Step);
            Assert.Empty(TickRecorder.GetSampleStepAllocationsAndReset());
        }
        finally
        {
            TickRecorder.SetSteps(previousSteps);
            TickRecorder.FlightRecorderEnabled = previousEnabled;
        }
    }

    [Fact]
    public void TickRecorderHasNoSteadyStateAllocation()
    {
        string[] previousSteps = TickRecorder.StepNames.ToArray();
        bool previousEnabled = TickRecorder.FlightRecorderEnabled;

        try
        {
            TickRecorder.FlightRecorderEnabled = false;
            TickRecorder.SetSteps(["A", "B"]);

            for (int i = 0; i < TickRecorder.HistoryTicks + 10; i++)
                RunEmptyTick();

            long allocated = GC.GetAllocatedBytesForCurrentThread();

            for (int i = 0; i < 1000; i++)
                RunEmptyTick();

            // A GC started by another test thread makes EndTick read GCMemoryInfo (a few hundred bytes),
            // so allow for that; any per-tick allocation would be 1000 times larger than this.
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - allocated, 0, 8 * 1024);
        }
        finally
        {
            TickRecorder.SetSteps(previousSteps);
            TickRecorder.FlightRecorderEnabled = previousEnabled;
        }

        static void RunEmptyTick()
        {
            TickRecorder.BeginTick();
            TickRecorder.BeginStep(0);
            TickRecorder.EndStep(0);
            TickRecorder.BeginStep(1);
            TickRecorder.EndStep(1);
            TickRecorder.EndTick();
        }
    }
}
