using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using DOL.GS;
using DOL.GS.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// No world, database, network, webhook, disk writer, or real emergency actions.
int accountCount = args.Length > 0 ? int.Parse(args[0]) : 1000;
int rounds = args.Length > 1 ? int.Parse(args[1]) : 5;
if (accountCount < 1 || accountCount > 10_000 || rounds < 1) throw new ArgumentOutOfRangeException();
const int operations = 200_000;
int workers = Math.Min(8, Environment.ProcessorCount);
EconomyGain[] gains = new EconomyGain[accountCount];
for (int i = 0; i < gains.Length; i++)
    gains[i] = new("Account" + i, "CharacterId" + i, "Character" + i, 40, 1, 1,
        10000, 20000, 300, EconomyGainKind.GeneratedMoney, (int)EMoneySource.MobKill,
        1, 0, 100000, 100001, DateTime.UtcNow, "NpcId", "Monster");
EconomyGain[] xpGains = new EconomyGain[accountCount];
for (int i = 0; i < xpGains.Length; i++) xpGains[i] = gains[i] with
    { Kind = EconomyGainKind.Experience, Source = (int)eXPSource.NPC, Amount = 100, LevelFractions = 0.00000001 };

var runs = new List<Measurement>();
// One unreported round primes JIT and serializer caches; all rounds perform the same work.
for (int round = -1; round < rounds; round++)
{
    var detector = new EconomyExploitDetector(new());
    for (int i = 0; i < operations; i++) detector.Record(gains[i % accountCount], 0);
    Collect();
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    long start = Stopwatch.GetTimestamp();
    for (int i = 0; i < operations; i++) detector.Record(gains[i % accountCount], 0);
    double singleNs = Stopwatch.GetElapsedTime(start).TotalNanoseconds / operations;
    long singleAllocated = GC.GetAllocatedBytesForCurrentThread() - allocated;

    start = Stopwatch.GetTimestamp();
    Parallel.For(0, workers, worker =>
    {
        for (int i = worker; i < operations; i += workers) detector.Record(gains[i % accountCount], 0);
    });
    double contendedNs = Stopwatch.GetElapsedTime(start).TotalNanoseconds / operations;

    allocated = GC.GetAllocatedBytesForCurrentThread();
    start = Stopwatch.GetTimestamp();
    var sweep = detector.Sweep(60_000);
    double sweepMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    long sweepAllocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
    long bytes = 0;
    allocated = GC.GetAllocatedBytesForCurrentThread();
    start = Stopwatch.GetTimestamp();
    foreach (var summary in sweep.Summaries) bytes += AuditEnvelopeBytes(summary);
    double jsonMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    long jsonAllocated = GC.GetAllocatedBytesForCurrentThread() - allocated;

    // A separate producer records rewards while another thread repeatedly sweeps.
    // Tail latencies include scheduling/GC; they are not a measurement of lock time alone.
    long[] latencies = new long[50_000];
    using var begin = new ManualResetEventSlim();
    int finished = 0;
    var producer = new Thread(() =>
    {
        begin.Wait();
        for (int i = 0; i < latencies.Length; i++)
        {
            long tick = Stopwatch.GetTimestamp();
            detector.Record(gains[i % accountCount], 60_000);
            latencies[i] = Stopwatch.GetTimestamp() - tick;
        }
        Volatile.Write(ref finished, 1);
    });
    producer.Start();
    begin.Set();
    while (Volatile.Read(ref finished) == 0) detector.Sweep(60_000);
    producer.Join();
    Array.Sort(latencies);
    double tickToUs = 1_000_000.0 / Stopwatch.Frequency;
    var xpDetector = new EconomyExploitDetector(new());
    for (int i = 0; i < operations; i++) xpDetector.Record(xpGains[i % accountCount], 0);
    allocated = GC.GetAllocatedBytesForCurrentThread();
    start = Stopwatch.GetTimestamp();
    for (int i = 0; i < operations; i++) xpDetector.Record(xpGains[i % accountCount], 0);
    double xpNs = Stopwatch.GetElapsedTime(start).TotalNanoseconds / operations;
    long xpAllocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
    start = Stopwatch.GetTimestamp();
    Parallel.For(0, workers, worker =>
    {
        for (int i = worker; i < operations; i += workers) xpDetector.Record(xpGains[i % accountCount], 0);
    });
    double xpContendedNs = Stopwatch.GetElapsedTime(start).TotalNanoseconds / operations;
    if (round >= 0) runs.Add(new(singleNs, singleAllocated, contendedNs, sweepMs,
        sweepAllocated, jsonMs, jsonAllocated, bytes, latencies[(int)(latencies.Length * 0.99)] * tickToUs,
        latencies[(int)(latencies.Length * 0.999)] * tickToUs, latencies[^1] * tickToUs,
        xpNs, xpAllocated, xpContendedNs));
    GC.KeepAlive(detector);
    GC.KeepAlive(xpDetector);
}

Collect();
long memoryBefore = GC.GetTotalMemory(true);
var retained = new EconomyExploitDetector(new());
foreach (var gain in gains) retained.Record(gain, 0);
long retainedBytes = GC.GetTotalMemory(true) - memoryBefore;
GC.KeepAlive(retained);
var report = new
{
    Runtime = RuntimeInformation.FrameworkDescription,
    Environment.ProcessorCount, Workers = workers, Accounts = accountCount, Operations = operations, Rounds = rounds,
    Note = "Median of warmed Release runs. Detector only; JSON envelope matches AuditLogService.Record. No disk/network. Concurrent tails include scheduling/GC.",
    SingleThreadNsPerReward = Median(runs.Select(x => x.SingleNs)),
    SingleThreadAllocatedBytes = Median(runs.Select(x => (double)x.SingleAllocated)),
    ContendedNsPerReward = Median(runs.Select(x => x.ContendedNs)),
    XpSingleThreadNsPerReward = Median(runs.Select(x => x.XpNs)),
    XpSingleThreadAllocatedBytes = Median(runs.Select(x => (double)x.XpAllocated)),
    XpContendedNsPerReward = Median(runs.Select(x => x.XpContendedNs)),
    SweepMs = Median(runs.Select(x => x.SweepMs)),
    SweepAllocatedBytes = Median(runs.Select(x => (double)x.SweepAllocated)),
    JsonMs = Median(runs.Select(x => x.JsonMs)),
    JsonAllocatedBytes = Median(runs.Select(x => (double)x.JsonAllocated)),
    NdjsonBytesPerMinute = Median(runs.Select(x => (double)x.Bytes)),
    RecordDuringSweepP99Us = Median(runs.Select(x => x.P99Us)),
    RecordDuringSweepP999Us = Median(runs.Select(x => x.P999Us)),
    RecordDuringSweepMaxUs = Median(runs.Select(x => x.MaxUs)),
    RetainedBytes = retainedBytes,
    CraftingCosts = MeasureCraftingCosts(gains, rounds)
};
Console.WriteLine(JsonConvert.SerializeObject(report, Formatting.Indented));

static long AuditEnvelopeBytes(object summary)
{
    string details = JsonConvert.SerializeObject(summary, Formatting.None);
    string record = JsonConvert.SerializeObject(new
    {
        EventId = Guid.NewGuid().ToString("N"), Date = DateTime.UtcNow,
        OwnerID = "CharacterId", OwnerName = "Character", Type = "EconomyGainSummary", Details = new JRaw(details)
    }, Formatting.None);
    return Encoding.UTF8.GetByteCount(record) + 1;
}
static void Collect() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
static object MeasureCraftingCosts(EconomyGain[] accounts, int rounds)
{
    // Keep the same harness usable against older detector sources for before/after runs.
    if (!Enum.TryParse<EconomyGainKind>("CraftingExpense", out var expenseKind)) return null;
    EconomyGain[] purchases = new EconomyGain[accounts.Length], sales = new EconomyGain[accounts.Length];
    for (int i = 0; i < accounts.Length; i++)
    {
        purchases[i] = accounts[i] with { Kind = expenseKind, Source = (int)EMoneySource.CraftingMaterialPurchase, Amount = 2 };
        sales[i] = accounts[i] with { Source = (int)EMoneySource.SellItem };
    }
    List<double> times = new(), allocations = new();
    for (int round = -1; round < rounds; round++)
    {
        var detector = new EconomyExploitDetector(new());
        // Prime account dictionaries, lazy credit rings and source counters.
        for (int i = 0; i < accounts.Length; i++)
        {
            detector.Record(purchases[i], 0);
            detector.Record(sales[i], 0);
        }
        Collect();
        long allocated = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
        for (int i = 0; i < 200_000; i++)
        {
            int index = i % accounts.Length;
            detector.Record(purchases[index], 0);
            detector.Record(sales[index], 0);
        }
        double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / 200_000;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        if (round >= 0) { times.Add(ns); allocations.Add(bytes); }
        GC.KeepAlive(detector);
    }
    return new { PurchaseAndSaleNsPerPair = Median(times), SteadyStateAllocatedBytes = Median(allocations) };
}
static double Median(IEnumerable<double> values)
{
    double[] sorted = values.Order().ToArray();
    return sorted[sorted.Length / 2];
}
record Measurement(double SingleNs, long SingleAllocated, double ContendedNs,
    double SweepMs, long SweepAllocated, double JsonMs, long JsonAllocated, long Bytes,
    double P99Us, double P999Us, double MaxUs, double XpNs, long XpAllocated, double XpContendedNs);
