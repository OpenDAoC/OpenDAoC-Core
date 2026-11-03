using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using DOL.GS;

int samples = args.Length > 0 ? int.Parse(args[0]) : 9;
Console.WriteLine(JsonSerializer.Serialize(new { runtime = Environment.Version.ToString(), Environment.ProcessorCount, samples }));
foreach (int count in new[] { 0, 1, 37, 266, 2152 })
{
    CacheFixture.Populate(count);
    var line = new SpellLine(CacheFixture.Key, "Synthetic line", "", false);
    var absentLine = new SpellLine("absent-benchmark-line", "Absent line", "", false);
    foreach (string scenario in new[] { "first", "middle", "last", "miss", "global-fallback", "null-line", "unknown-line" })
    {
        if (count == 0 && scenario is "first" or "middle" or "last") continue;
        int id = scenario switch
        {
            "first" => CacheFixture.BaseId,
            "middle" => CacheFixture.BaseId + count / 2,
            "last" => CacheFixture.BaseId + count - 1,
            "miss" => -1,
            _ => CacheFixture.FallbackId
        };
        SpellLine? selectedLine = scenario == "null-line" ? null : scenario == "unknown-line" ? absentLine : line;
        int expectedLevel = scenario is "first" or "middle" or "last" ? (id - CacheFixture.BaseId) % 50 + 2 : scenario == "miss" ? 0 : 1;
        int iterations = Math.Clamp(262_144 / Math.Max(count, 1), 64, 16_384);
        long Run()
        {
            long checksum = 0;
            for (int i = 0; i < iterations; i++)
            {
                Spell? result = SkillBase.FindSpell(id, selectedLine);
                if (result == null)
                {
                    if (expectedLevel != 0) throw new InvalidOperationException("Missing expected spell.");
                }
                else
                {
                    if (result.ID != id || result.Level != expectedLevel) throw new InvalidOperationException("Wrong spell or line level.");
                    checksum += result.ID + result.Level;
                    // Mutating the returned clone must not change subsequent lookups.
                    result.Level = -100;
                }
            }
            return checksum;
        }

        long warmup = Stopwatch.GetTimestamp();
        int warmupRuns = 0;
        do { Run(); warmupRuns++; }
        while (warmupRuns < 2 || Stopwatch.GetElapsedTime(warmup).TotalMilliseconds < 150);

        double[] elapsed = new double[samples];
        long[] allocated = new long[samples];
        long expectedChecksum = expectedLevel == 0 ? 0 : (long)(id + expectedLevel) * iterations;
        for (int sample = 0; sample < samples; sample++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            long checksum = Run();
            elapsed[sample] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            allocated[sample] = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
            if (checksum != expectedChecksum) throw new InvalidOperationException("Checksum mismatch.");
        }
        Console.WriteLine(JsonSerializer.Serialize(new { count, scenario, iterations, elapsedMs = elapsed, allocatedBytes = allocated, checksum = expectedChecksum }));
    }
}

sealed class CacheFixture : SkillBase
{
    public const string Key = "spell-lookup-benchmark";
    public const int BaseId = 100_000;
    public const int FallbackId = 200_000;
    private static readonly ReaderWriterLockSlim Sync = (ReaderWriterLockSlim)typeof(SkillBase)
        .GetField("m_syncLockUpdates", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    public static void Populate(int count)
    {
        Sync.EnterWriteLock();
        try
        {
            m_spellIndex.Clear();
            var spells = new List<Spell>(count);
            for (int i = 0; i < count; i++)
            {
                // Ordinary production Spell objects, with the real MemberwiseClone implementation.
                spells.Add(new Spell("Line spell", BaseId + i, 1, i % 50 + 2, 0, eSpellType.DirectDamage));
                m_spellIndex[BaseId + i] = new Spell("Global spell", BaseId + i, 1, 1, 0, eSpellType.DirectDamage);
            }
            m_lineSpells[Key] = spells;
            m_spellIndex[FallbackId] = new Spell("Global fallback", FallbackId, 1, 1, 0, eSpellType.DirectDamage);
        }
        finally { Sync.ExitWriteLock(); }
    }
}
