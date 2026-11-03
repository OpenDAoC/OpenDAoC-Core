using System.Diagnostics;
using System.Text.Json;
using DOL.GS;
using XpBreakdownBenchmark;

// Measures BTPlayer.RecordExperienceForCurrentLevel, the per-level XP source bookkeeping that
// GamePlayer.GainExperience runs on every XP gain (each group member on every mob kill, quests,
// exploration). Each scenario first replays a number of earlier kills through the same real method so
// the stored per-level breakdown has a realistic size, then times further gains. Every sample also
// reads DBPlayerSettings.ExperienceSourceDataThisLevel once, as a settings save would.
int samples = args.Length > 0 ? int.Parse(args[0]) : 9;
const int OpsPerSample = 2000;

foreach (string scenario in new[] { "solo-kill", "group4-kill", "group4-quest" })
{
    foreach (int priorKills in new[] { 10, 100, 1000 })
    {
        var fixture = new XpFixture();
        fixture.SeedPriorKills(priorKills);
        fixture.UseTimedGroup(scenario == "solo-kill" ? 1 : 4);
        bool kill = scenario != "group4-quest";
        int breakdownBytes = fixture.Settings.ExperienceSourceDataThisLevel.Length;

        long Run()
        {
            long length = 0;
            for (int i = 0; i < OpsPerSample; i++)
            {
                if (kill)
                    fixture.Kill(1000 + i % 7);
                else
                    fixture.Quest(1000 + i % 7);
            }
            length += fixture.Settings.ExperienceSourceDataThisLevel.Length;
            return length;
        }

        long warmup = Stopwatch.GetTimestamp();
        int warmupRuns = 0;
        do { Run(); warmupRuns++; }
        while (warmupRuns < 2 || Stopwatch.GetElapsedTime(warmup).TotalMilliseconds < 200);

        double[] elapsedUs = new double[samples];
        long[] allocated = new long[samples];
        for (int sample = 0; sample < samples; sample++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            long length = Run();
            elapsedUs[sample] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / OpsPerSample;
            allocated[sample] = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
            if (length <= 2) throw new InvalidOperationException("Experience breakdown was not written.");
        }

        fixture.Verify();
        long[] sortedAllocated = (long[])allocated.Clone();
        Array.Sort(sortedAllocated);
        Console.WriteLine(JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["bench"] = "XpBreakdown",
            ["case"] = scenario,
            ["param"] = priorKills,
            ["unit"] = "us/op",
            ["samples"] = elapsedUs.Select(v => Math.Round(v, 4)).ToArray(),
            ["bytesPerOp"] = Math.Round((double)sortedAllocated[samples / 2] / OpsPerSample, 1),
        }));
        Console.Error.WriteLine($"{scenario} priorKills={priorKills}: breakdown JSON {breakdownBytes} chars before timing");
    }
}
