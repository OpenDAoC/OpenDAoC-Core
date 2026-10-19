using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Blackthorn.GameLab;
using DOL.AI.Brain;
using DOL.GS;
using DOL.GS.Keeps;
using OpenDAoC.Pathing;

// Measures the NPC follow decision path (NpcMovementComponent.FollowTick) against a real Detour navmesh,
// and the throughput of the navmesh lookups every pathfinding call goes through.
//
// args: [samples=7] [dataDir=D:/Projects/blackthorn/blackthorn-core/Debug] [zoneId=110]
// dataDir must contain lib/Detour.dll and navmesh/zoneNNN.nav. Nothing is written there.

int samples = args.Length > 0 ? int.Parse(args[0]) : 7;
string dataDir = args.Length > 1 ? args[1] : "D:/Projects/blackthorn/blackthorn-core/Debug";
ushort zoneId = args.Length > 2 ? ushort.Parse(args[2]) : (ushort) 110;
const string BENCH = "NpcFollowNavmesh";
const int PAIRS = 16;
const double MEASURE_SECONDS = 10;
const double WARMUP_SECONDS = 1;
const float RAW_Z_OFFSET = 4f; // Client positions sit slightly off the navmesh surface.

string navPath = Path.GetFullPath(Path.Combine(dataDir, "navmesh", $"zone{zoneId:D3}.nav"));
if (!File.Exists(navPath))
    throw new FileNotFoundException("Navmesh not found.", navPath);

(Vector3 boundsMin, Vector3 boundsMax) = NavFile.ReadBounds(navPath);
Environment.CurrentDirectory = dataDir; // LoadNavMesh and the Detour resolver look relative to the working directory.

if (!DetourNavMesh.TryProbeNativeLibrary(out Exception? probeError))
    throw new InvalidOperationException("Detour native library not loadable.", probeError);

using GameLabWorld world = GameLabWorld.Start(1234);
Region region = (Region) typeof(GameLabWorld).GetMethod("GetOrCreateRegion", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(world, [(ushort) 1])!;
int zoneX = (int) MathF.Floor(boundsMin.X) - 64;
int zoneY = (int) MathF.Floor(boundsMin.Y) - 64;
int zoneW = (int) MathF.Ceiling(boundsMax.X - boundsMin.X) + 128;
int zoneH = (int) MathF.Ceiling(boundsMax.Y - boundsMin.Y) + 128;
Zone zone = new(region, zoneId, $"Bench zone {zoneId}", zoneX, zoneY, zoneW, zoneH, zoneId, false, 0, false, 0, 0, 0, 0, 0, true);
region.Zones.Insert(0, zone);
Environment.CurrentDirectory = dataDir; // The server setup may have moved it.
LocalPathfindingMgr.LoadNavMesh(zone);
if (!zone.IsPathfindingEnabled)
    throw new InvalidOperationException($"Navmesh did not load (cwd {Environment.CurrentDirectory}, direct load {(DetourNavMesh.TryLoad(navPath) != null ? "ok" : "failed")}).");

LocalPathfindingMgr local = PathfindingProvider.LocalPathfindingMgr;
CountingPathfindingMgr counting = new(local);
PathfindingProvider.SetPathfindingMgr(counting);
EDtPolyFlags[] filters = local.DefaultFilters;
Vector3 meshCenter = local.GetClosestPoint(zone, (boundsMin + boundsMax) / 2, (boundsMax.X - boundsMin.X) / 2, (boundsMax.Y - boundsMin.Y) / 2, 4096, filters)
    ?? throw new InvalidOperationException("No mesh point near the navmesh center.");

Console.WriteLine(JsonSerializer.Serialize(new { runtime = Environment.Version.ToString(), Environment.ProcessorCount, samples, zone = zoneId, followCheckMs = DOL.GS.ServerProperties.Properties.GAMENPC_FOLLOWCHECK_TIME, pairs = PAIRS, seconds = MEASURE_SECONDS }));

// (a) Follow decision path. param = target speed in units/s: 0 = stationary in melee, 60 = strafing/walking, 191 = running.
foreach (int targetSpeed in new[] { 0, 60, 191 })
{
    double[] snaps = new double[samples];
    double[] queries = new double[samples];
    double[] locks = new double[samples];
    double[] gaps = new double[samples];

    for (int sample = 0; sample < samples; sample++)
    {
        Random rng = new(1000 * targetSpeed + sample);
        List<FollowPair> pairs = [];

        for (int i = 0; i < PAIRS; i++)
        {
            Route route = Route.Create(local, zone, meshCenter, filters, rng);
            float startS = 150f;
            Vector3 playerPos = route.At(startS) + new Vector3(0, 0, RAW_Z_OFFSET);
            GameLabPlayer player = world.SpawnPlayer(new GameLabPlayerSpec($"T{targetSpeed}s{sample}p{i}", DOL.GS.eRealm.Albion, 50,
                new GameLabPosition(1, (int) playerPos.X, (int) playerPos.Y, (int) playerPos.Z, 0)));
            GameLabNpc npc = world.SpawnNpc(() => new GameNPC(), $"N{targetSpeed}s{sample}n{i}", player);
            GameNPC body = npc.Value;
            body.Realm = DOL.GS.eRealm.None;
            body.MaxSpeedBase = 191;
            body.Level = 50;
            if (body.Brain is StandardMobBrain brain)
            {
                brain.AggroLevel = 0;
                brain.AggroRange = 0;
            }

            // Start within melee/follow range, behind the target on its route.
            Vector3 npcPos = route.At(startS - body.StickMinimumRange * 0.6f);
            world.Place(npc, new GameLabPosition(1, (int) npcPos.X, (int) npcPos.Y, (int) npcPos.Z, 0));
            body.movementComponent.ForceUpdatePosition();
            body.Follow(player.Value, body.StickMinimumRange, body.StickMaximumRange);
            pairs.Add(new FollowPair(player, npc, route, startS));
        }

        double tickMs = Math.Ceiling(GameLoop.TickDuration);
        double t = 0;
        void Step()
        {
            t += tickMs / 1000.0;
            foreach (FollowPair pair in pairs)
            {
                Vector3 pos = pair.Route.PingPong(pair.StartS + (float) (targetSpeed * t)) + new Vector3(0, 0, RAW_Z_OFFSET);
                pair.Player.Value.OnPositionUpdateFromPacket(pos);
            }

            world.AdvanceBy(TimeSpan.FromMilliseconds(tickMs));
        }

        while (t < WARMUP_SECONDS)
            Step();

        counting.Reset();
        double gapSum = 0;
        long gapCount = 0;
        double measureEnd = t + MEASURE_SECONDS;

        while (t < measureEnd)
        {
            Step();
            foreach (FollowPair pair in pairs)
            {
                GameNPC body = pair.Npc.Value;
                GamePlayer target = pair.Player.Value;
                gapSum += MathF.Sqrt((body.X - target.X) * (float) (body.X - target.X) + (body.Y - target.Y) * (float) (body.Y - target.Y));
                gapCount++;
            }
        }

        double npcSeconds = PAIRS * MEASURE_SECONDS;
        snaps[sample] = counting.Snaps / npcSeconds;
        queries[sample] = counting.NativeQueries / npcSeconds;
        locks[sample] = counting.MeshLookups / npcSeconds;
        gaps[sample] = gapSum / gapCount;

        int stillFollowing = 0;
        foreach (FollowPair pair in pairs)
        {
            if (pair.Npc.Value.FollowTarget == pair.Player.Value)
                stillFollowing++;

            pair.Npc.Value.StopMoving();
            pair.Npc.Value.RemoveFromWorld();
            pair.Player.Value.ObjectState = GameObject.eObjectState.Deleted;
        }

        world.AdvanceBy(TimeSpan.FromMilliseconds(tickMs));
        if (stillFollowing != PAIRS)
            Console.Error.WriteLine($"speed {targetSpeed} sample {sample}: only {stillFollowing}/{PAIRS} NPCs still following");
    }

    Emit("follow-snaps", targetSpeed, "calls/npc-s", snaps);
    Emit("follow-navmesh-queries", targetSpeed, "calls/npc-s", queries);
    Emit("follow-zone-lookups", targetSpeed, "calls/npc-s", locks);
    Emit("follow-gap", targetSpeed, "units", gaps);
}

PathfindingProvider.SetPathfindingMgr(local);

// (b) Concurrent navmesh lookup throughput through the real LocalPathfindingMgr.
foreach (bool snap in new[] { false, true })
{
    string op = snap ? "snap-throughput" : "revision-throughput";
    Throughput(snap, 1, 500); // JIT warmup.

    foreach (int threads in new[] { 1, 4, 8, 12 })
    {
        double[] rates = new double[samples];
        Throughput(snap, threads, 100);
        for (int sample = 0; sample < samples; sample++)
            rates[sample] = Throughput(snap, threads, 300);

        Emit(op, threads, "calls/s", rates);
    }
}

double Throughput(bool snap, int threads, int durationMs)
{
    double[] perThreadRate = new double[threads];
    using Barrier barrier = new(threads);
    Thread[] workers = new Thread[threads];
    long duration = Stopwatch.Frequency * durationMs / 1000;

    for (int w = 0; w < threads; w++)
    {
        int index = w;
        workers[w] = new Thread(() =>
        {
            Vector3 basePos = meshCenter + new Vector3(index * 7, -index * 5, 0);
            long calls = 0;
            long sink = 0;
            // Create the per-thread query outside the timed window.
            Vector3 warm = basePos;
            local.TrySnapToMesh(zone, ref warm, 128f);
            barrier.SignalAndWait();
            long begin = Stopwatch.GetTimestamp();
            long stop = begin + duration;
            long now;

            do
            {
                for (int i = 0; i < 64; i++)
                {
                    if (snap)
                    {
                        Vector3 p = basePos + new Vector3(i, 0, 0);
                        if (local.TrySnapToMesh(zone, ref p, 128f))
                            sink++;
                    }
                    else
                        sink += local.GetNavigationRevision(zone);
                }

                calls += 64;
                now = Stopwatch.GetTimestamp();
            }
            while (now < stop);

            perThreadRate[index] = (calls + (sink & 0)) / ((now - begin) / (double) Stopwatch.Frequency);
        })
        { IsBackground = true };
    }

    GC.Collect();
    foreach (Thread worker in workers)
        worker.Start();
    foreach (Thread worker in workers)
        worker.Join();

    return perThreadRate.Sum();
}

void Emit(string scenario, double param, string unit, double[] values)
{
    Console.WriteLine(JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["bench"] = BENCH,
        ["case"] = scenario,
        ["param"] = param,
        ["unit"] = unit,
        ["samples"] = values.Select(v => Math.Round(v, 3)).ToArray(),
        ["bytesPerOp"] = null
    }));
}

sealed record FollowPair(GameLabPlayer Player, GameLabNpc Npc, Route Route, float StartS);

sealed class Route
{
    private readonly Vector3[] _points;
    private readonly float[] _cumulative;
    public float Length { get; }

    private Route(Vector3[] points)
    {
        _points = points;
        _cumulative = new float[points.Length];
        for (int i = 1; i < points.Length; i++)
            _cumulative[i] = _cumulative[i - 1] + Vector3.Distance(points[i - 1], points[i]);
        Length = _cumulative[^1];
    }

    public static Route Create(IPathfindingMgr mgr, Zone zone, Vector3 center, EDtPolyFlags[] filters, Random rng)
    {
        WrappedPathfindingNode[] nodes = new WrappedPathfindingNode[512];
        for (int attempt = 0; attempt < 500; attempt++)
        {
            Vector3 offset = new((float) (rng.NextDouble() * 6000 - 3000), (float) (rng.NextDouble() * 6000 - 3000), 0);
            Vector3? a = mgr.GetClosestPoint(zone, center + offset, 256, 256, 2048, filters);
            if (!a.HasValue)
                continue;
            Vector3 offsetB = new((float) (rng.NextDouble() * 3000 - 1500), (float) (rng.NextDouble() * 3000 - 1500), 0);
            Vector3? b = mgr.GetClosestPoint(zone, a.Value + offsetB, 256, 256, 2048, filters);
            if (!b.HasValue || Vector3.Distance(a.Value, b.Value) < 1000)
                continue;
            PathfindingResult result = mgr.GetPathStraight(zone, a.Value, b.Value, filters, nodes);
            if (result.Status is not PathfindingStatus.PathFound || result.NodeCount < 2)
                continue;
            Vector3[] points = new Vector3[result.NodeCount];
            for (int i = 0; i < points.Length; i++)
                points[i] = nodes[i].Position;
            Route route = new(points);
            if (route.Length >= 1000)
                return route;
        }

        throw new InvalidOperationException("Could not find a walkable route on the navmesh.");
    }

    public Vector3 At(float s)
    {
        s = Math.Clamp(s, 0, Length);
        int i = Array.BinarySearch(_cumulative, s);
        if (i >= 0)
            return _points[i];
        i = ~i;
        float segment = _cumulative[i] - _cumulative[i - 1];
        float f = segment <= 0 ? 0 : (s - _cumulative[i - 1]) / segment;
        return Vector3.Lerp(_points[i - 1], _points[i], f);
    }

    public Vector3 PingPong(float s)
    {
        float period = 2 * Length;
        s %= period;
        return At(s <= Length ? s : period - s);
    }
}

static class NavFile
{
    // dtNavMeshSetHeader { int magic, version, numTiles; dtNavMeshParams (28 bytes) } then per tile
    // { ulong ref; int size; (pad) } + tile data starting with dtMeshHeader (bmin at 72, bmax at 84, Recast x/z-up/y, 1/32 scale).
    public static (Vector3 Min, Vector3 Max) ReadBounds(string path)
    {
        using BinaryReader reader = new(File.OpenRead(path));
        if (reader.ReadInt32() != 0x4d534554)
            throw new InvalidDataException("Not a navmesh set.");
        reader.ReadInt32();
        int tiles = reader.ReadInt32();
        reader.BaseStream.Position = 40;
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);

        for (int t = 0; t < tiles; t++)
        {
            ulong tileRef = reader.ReadUInt64();
            int size = reader.ReadInt32();
            reader.ReadInt32();
            if (tileRef == 0 || size == 0)
                break;
            long dataStart = reader.BaseStream.Position;
            reader.BaseStream.Position = dataStart + 72;
            Vector3 bmin = RecastCoords.FromRecastFloats(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            Vector3 bmax = RecastCoords.FromRecastFloats(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            min = Vector3.Min(min, Vector3.Min(bmin, bmax));
            max = Vector3.Max(max, Vector3.Max(bmin, bmax));
            reader.BaseStream.Position = dataStart + size;
        }

        return (min, max);
    }
}

// Delegates to the real manager and counts the calls the follow path makes.
sealed class CountingPathfindingMgr(IPathfindingMgr inner) : IPathfindingMgr
{
    private long _snaps;
    private long _nativeQueries;
    private long _meshLookups;
    public long Snaps => Interlocked.Read(ref _snaps);
    /// <summary>Calls that run a native Detour query.</summary>
    public long NativeQueries => Interlocked.Read(ref _nativeQueries);
    /// <summary>Calls that resolve the zone's mesh or revision (the shared lookups behind every query).</summary>
    public long MeshLookups => Interlocked.Read(ref _meshLookups);

    public void Reset()
    {
        Interlocked.Exchange(ref _snaps, 0);
        Interlocked.Exchange(ref _nativeQueries, 0);
        Interlocked.Exchange(ref _meshLookups, 0);
    }

    private void Query()
    {
        Interlocked.Increment(ref _nativeQueries);
        Interlocked.Increment(ref _meshLookups);
    }

    public bool Init() => inner.Init();
    public void Stop() => inner.Stop();
    public bool RegisterDoor(GameDoorBase door) => inner.RegisterDoor(door);
    public bool UpdateDoorFlags(GameDoorBase door) => inner.UpdateDoorFlags(door);
    public bool RegisterKeepWall(GameKeepComponent component) => inner.RegisterKeepWall(component);
    public bool UpdateKeepWallFlags(GameKeepComponent component) => inner.UpdateKeepWallFlags(component);
    public long GetNavigationRevision(Zone zone) { Interlocked.Increment(ref _meshLookups); return inner.GetNavigationRevision(zone); }
    public PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes) { Query(); return inner.GetPathStraight(zone, start, end, filters, nodes); }
    public Vector3? GetMoveAlongSurface(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters) { Query(); return inner.GetMoveAlongSurface(zone, start, end, filters); }
    public Vector3? GetRandomPoint(Zone zone, Vector3 position, float radius, EDtPolyFlags[] filters) { Query(); return inner.GetRandomPoint(zone, position, radius, filters); }
    public Vector3? GetClosestPoint(Zone zone, Vector3 position, EDtPolyFlags[] filters) { Query(); return inner.GetClosestPoint(zone, position, filters); }
    public Vector3? GetClosestPoint(Zone zone, Vector3 position, float xRange, float yRange, float zRange, EDtPolyFlags[] filters) { Query(); return inner.GetClosestPoint(zone, position, xRange, yRange, zRange, filters); }
    public Vector3? GetClosestPointInBounds(Zone zone, Vector3 origin, Vector3 minOffset, Vector3 maxOffset, EDtPolyFlags[] filters) { Query(); return inner.GetClosestPointInBounds(zone, origin, minOffset, maxOffset, filters); }
    public Vector3? GetRoofAbove(Zone zone, Vector3 position, float maxHeight, EDtPolyFlags[] filters) { Query(); return inner.GetRoofAbove(zone, position, maxHeight, filters); }
    public Vector3? GetFloorBeneath(Zone zone, Vector3 position, float maxDepth, EDtPolyFlags[] filters) { Query(); return inner.GetFloorBeneath(zone, position, maxDepth, filters); }
    public bool TryGetSurfaceFlags(Zone zone, Vector3 position, out EDtPolyFlags flags) { Query(); return inner.TryGetSurfaceFlags(zone, position, out flags); }
    public bool TrySnapToMesh(Zone zone, ref Vector3 position, float range) { Query(); Interlocked.Increment(ref _snaps); return inner.TrySnapToMesh(zone, ref position, range); }
    public bool HasLineOfSight(Zone zone, Vector3 position, Vector3 target, EDtPolyFlags[] filters) { Query(); return inner.HasLineOfSight(zone, position, target, filters); }
    public bool HasNavmesh(Zone zone) { Interlocked.Increment(ref _meshLookups); return inner.HasNavmesh(zone); }
    public bool IsAvailable => inner.IsAvailable;
    public EDtPolyFlags[] DefaultFilters => inner.DefaultFilters;
    public EDtPolyFlags[] BlockingDoorAvoidanceFilters => inner.BlockingDoorAvoidanceFilters;
}
