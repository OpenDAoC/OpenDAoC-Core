using System.Diagnostics;
using System.Reflection;
using DOL.GS;
using DOL.GS.Quests;

const int questCount = 5_000;
const int measuredReads = 20_000;
const int warmupReads = 1_000;

List<PlayerRewardQuestProgress> quests = new(questCount);
for (int i = 0; i < questCount; i++)
{
    quests.Add(null!);
}

FieldInfo cacheField = typeof(GameObject).GetField(
    "_dataQuestCache",
    BindingFlags.Static | BindingFlags.NonPublic)
    ?? throw new InvalidOperationException("Could not locate the data quest cache field.");
cacheField.SetValue(null, quests);

// Newer implementations publish a read-only snapshot separately from the mutable writer list.
// Set it when present so the same harness can benchmark both revisions of GameObject.
FieldInfo? snapshotField = typeof(GameObject).GetField(
    "_dataQuestCacheSnapshot",
    BindingFlags.Static | BindingFlags.NonPublic);
snapshotField?.SetValue(null, quests.ToArray());

long checksum = 0;
for (int i = 0; i < warmupReads; i++)
{
    checksum += GameObject.DataQuestCache.Count;
}

GC.Collect();
GC.WaitForPendingFinalizers();
GC.Collect();

long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
int gen0Before = GC.CollectionCount(0);
int gen1Before = GC.CollectionCount(1);
int gen2Before = GC.CollectionCount(2);
Stopwatch stopwatch = Stopwatch.StartNew();

for (int i = 0; i < measuredReads; i++)
{
    checksum += GameObject.DataQuestCache.Count;
}

stopwatch.Stop();
long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

Console.WriteLine($"Quest count: {questCount:N0}");
Console.WriteLine($"Measured cache reads: {measuredReads:N0}");
Console.WriteLine($"Elapsed: {stopwatch.Elapsed.TotalMilliseconds:N3} ms");
Console.WriteLine($"Allocated: {allocatedBytes:N0} bytes");
Console.WriteLine($"Bytes/read: {(double)allocatedBytes / measuredReads:N2}");
Console.WriteLine($"Gen0/Gen1/Gen2 collections: {GC.CollectionCount(0) - gen0Before}/{GC.CollectionCount(1) - gen1Before}/{GC.CollectionCount(2) - gen2Before}");
Console.WriteLine($"Checksum: {checksum}");
