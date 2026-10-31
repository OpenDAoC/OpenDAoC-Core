using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using DOL.Database;
using DOL.Database.Diagnostics;
using DOL.GS;
using DOL.GS.ServerProperties;
using DOL.GS.Tests.Integration;
using DOL.Language;
using DOL.Logging;

// Game-loop cost of POST /time-trials/start: TimeTrialService.StartSelectedTrialOnGameLoop is
// called from a worker exactly like the launcher route, and this thread plays the game loop by
// calling TimeTrialService.Tick until the start completes. Only time, allocations and database
// round trips made inside those ticks count; work the start does off the loop is not loop time.
// Source regions are synthetic SQLite fixtures with N mob rows (kill_all_mobs, 50% kept).

int samples = args.Length > 0 ? int.Parse(args[0]) : 11;
const int Warmup = 2;
int[] mobCounts = { 100, 1000, 5000 };

LoggerManager.InitializeWithExplicitLibrary(string.Empty, LogLibrary.None);
TestGameServer.Install();
Properties.InitProperties();
try { LanguageMgr.Init(); } catch { }
GameLiving.LoadCalculators();
SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells, true);
WorldMgr.Init([]);
TickExecutor threadPool = new SerialTickExecutor(new TickExecutorInitParams(static _ => { }, static () => GameLoop.GameLoopTime));
threadPool.Start();
typeof(GameLoop).GetField("_tickExecutor", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, threadPool);
ClientService.Instance.BeginTick();

// Regions and their rows must exist before the service loads its definitions.
var regions = new Dictionary<int, Region>();
for (int i = 0; i < mobCounts.Length; i++)
    regions[mobCounts[i]] = Fixture.CreateSourceRegion((ushort)(600 + i), mobCounts[i]);

int loopThread = Environment.CurrentManagedThreadId;
bool inTick = false;
int loopQueries = 0;
DatabaseDiagnostics.OperationRecorded += _ =>
{
    if (Volatile.Read(ref inTick) && Environment.CurrentManagedThreadId == loopThread)
        Interlocked.Increment(ref loopQueries);
};

TimeTrialService service = TimeTrialService.Instance;
foreach (int count in mobCounts)
{
    Region region = regions[count];
    string definitionId = Fixture.DefinitionId(count);
    var elapsed = new List<double>();
    var bytes = new List<double>();
    var queries = new List<double>();
    for (int run = 0; run < Warmup + samples; run++)
    {
        GamePlayer leader = TestWorld.CreatePlayer(region, 32768, 32768);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        double loopMs = 0;
        long loopBytes = 0;
        Volatile.Write(ref loopQueries, 0);
        // The launcher route calls this from a request thread, never the game loop.
        Task<(bool Success, string Message)> start = Task.Factory.StartNew(() => service.StartSelectedTrialOnGameLoop(leader, definitionId), CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default).Result;
        long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 60;
        while (!start.IsCompleted)
        {
            if (Stopwatch.GetTimestamp() > deadline) throw new TimeoutException("Time Trial start did not complete.");
            Volatile.Write(ref inTick, true);
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            long tickStart = Stopwatch.GetTimestamp();
            service.Tick();
            loopMs += Stopwatch.GetElapsedTime(tickStart).TotalMilliseconds;
            loopBytes += GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            Volatile.Write(ref inTick, false);
            if (!start.IsCompleted)
                Thread.Sleep(1); // a real loop ticks every few ms, not in a hot spin
        }
        (bool success, string message) = start.Result;
        if (!success) throw new InvalidOperationException($"Start failed for {count} mobs: {message}");

        if (!service.TryGetReturnableRun(leader, out TimeTrialRunState trial, out _) && trial == null)
            throw new InvalidOperationException("Started run was not registered.");
        int expected = Fixture.ExpectedClones(count);
        if (trial.Instance.ObjectiveMobs.Count != expected)
            throw new InvalidOperationException($"Expected {expected} objective mobs, got {trial.Instance.ObjectiveMobs.Count}.");

        // Close the run (abandoned) and free the instance outside the measurement.
        WorldMgr.RemoveInstance(trial.Instance);
        TestWorld.RemovePlayer(leader);

        if (run < Warmup) continue;
        elapsed.Add(loopMs);
        bytes.Add(loopBytes);
        queries.Add(Volatile.Read(ref loopQueries));
    }
    Emit("loop-ms", count, "ms/op", elapsed, Median(bytes));
    Emit("loop-queries", count, "queries/start", queries, null);
}

static double Median(List<double> values)
{
    var sorted = values.OrderBy(v => v).ToList();
    return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
}

static void Emit(string scenario, int param, string unit, List<double> values, double? bytesPerOp) =>
    Console.WriteLine(JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["bench"] = "TimeTrialStart",
        ["case"] = scenario,
        ["param"] = param,
        ["unit"] = unit,
        ["samples"] = values.Select(v => Math.Round(v, 4)).ToArray(),
        ["bytesPerOp"] = bytesPerOp
    }));

static class Fixture
{
    private const int StaticObjects = 20;

    public static string DefinitionId(int mobCount) => $"bench_start_{mobCount}";

    // Every row is unnamed, so KeepShare keeps exactly half (rounded down).
    public static int ExpectedClones(int mobCount) => mobCount * 50 / 100;

    public static Region CreateSourceRegion(ushort id, int mobCount)
    {
        var regionData = new RegionData { Id = id, Name = $"bench-{id}", Description = $"bench-{id}", Mobs = Array.Empty<DbMob>() };
        var zoneData = new ZoneData { ZoneID = id, RegionID = id, OffX = 0, OffY = 0, Width = 8, Height = 8, Description = $"bench-zone-{id}" };
        WorldMap<RegionData>("m_regionData")[id] = regionData;
        WorldMap<List<ZoneData>>("m_zonesData")[id] = new List<ZoneData> { zoneData };
        Region region = WorldMgr.RegisterRegion(regionData);
        WorldMgr.RegisterZone(zoneData, id, id, zoneData.Description, 0, 0, 0, 0, 0, true);

        var random = new Random(id);
        var mobs = new List<DbMob>(mobCount);
        for (int i = 0; i < mobCount; i++)
            mobs.Add(new DbMob
            {
                Name = $"bench mob {i}",
                Region = id,
                X = random.Next(1000, 64000),
                Y = random.Next(1000, 64000),
                Z = 0,
                Level = 40,
                Model = 1,
                Realm = 0,
                Speed = 0,
                RoamingRange = 0
            });
        if (!GameServer.Database.AddObject(mobs)) throw new InvalidOperationException("Mob fixture insert failed.");

        var objects = new List<DbWorldObject>(StaticObjects);
        for (int i = 0; i < StaticObjects; i++)
            objects.Add(new DbWorldObject { Name = $"bench object {i}", LootTableName = string.Empty, Region = id, X = 2000 + i * 100, Y = 2000, Z = 0, Model = 1 });
        if (!GameServer.Database.AddObject(objects)) throw new InvalidOperationException("Static object fixture insert failed.");

        GameServer.Database.AddObject(new DbTimeTrialDefinition
        {
            DefinitionId = DefinitionId(mobCount),
            DisplayName = $"Bench {mobCount}",
            Realm = 0,
            SourceRegionId = id,
            SourceZoneId = 0,
            ObjectiveType = "kill_all_mobs",
            RulesetKey = $"bench_start_{mobCount}_v1",
            RulesetJson = "{\"minPlayers\":1,\"maxPlayers\":5,\"mobKeepPercent\":50,\"entryPosition\":{\"x\":32768,\"y\":32768,\"z\":0,\"heading\":0}}",
            Enabled = true
        });
        return region;
    }

    private static Dictionary<ushort, T> WorldMap<T>(string field)
    {
        FieldInfo info = typeof(WorldMgr).GetField(field, BindingFlags.NonPublic | BindingFlags.Static)!;
        var map = (Dictionary<ushort, T>)info.GetValue(null);
        if (map == null)
        {
            map = new Dictionary<ushort, T>();
            info.SetValue(null, map);
        }
        return map;
    }
}
