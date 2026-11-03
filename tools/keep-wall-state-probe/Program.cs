using System.Globalization;
using System.Numerics;
using OpenDAoC.Pathing;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
bool testLedge = args.Length == 6;
if (args.Length != 6 && !(args.Length == 7 && args[6] == "--crossing-only"))
{
    Console.Error.WriteLine("Usage: keep-wall-state-probe <zone.nav> <keep-id> <component-id> <world-x> <world-y> <standing-z> [--crossing-only]");
    return 2;
}

string navPath = Path.GetFullPath(args[0]);
int keepId = int.Parse(args[1]);
int componentId = int.Parse(args[2]);
Vector3 position = new(float.Parse(args[3]), float.Parse(args[4]), float.Parse(args[5]));
string[] claim = File.ReadLines(Path.ChangeExtension(navPath, ".keepwalls"))
    .Where(line => !string.IsNullOrWhiteSpace(line))
    .Select(line => line.Split(','))
    .Single(values => values.Length == 8 && int.Parse(values[0]) == keepId && int.Parse(values[1]) == componentId);
Vector3 center = new(float.Parse(claim[2]), float.Parse(claim[3]), float.Parse(claim[4]));
Vector3 extents = new(float.Parse(claim[5]), float.Parse(claim[6]), float.Parse(claim[7]));

using DetourNavMesh mesh = DetourNavMesh.Load(navPath);
using DetourNavMeshQuery query = mesh.CreateQuery();
if (KeepWallStateArchive.HasStates(navPath))
{
    var states = KeepWallTileStates.Load(mesh, navPath);
    states.InitializeIntact();
    EDtPolyFlags[] filter = [EDtPolyFlags.All ^ EDtPolyFlags.Disabled, EDtPolyFlags.BlockingWall | EDtPolyFlags.BlockingDoor];
    Vector3? CurrentFloor() => query.FindClosestPointInBounds(position, new(-3, -3, -4096), new(3, 3, 20), filter);
    Vector3? intact = CurrentFloor();
    states.SetState(keepId, componentId, true);
    Vector3? breached = CurrentFloor();
    states.SetState(keepId, componentId, false);
    Vector3? repaired = CurrentFloor();
    bool pass = !testLedge || (intact.HasValue && Math.Abs(intact.Value.Z - position.Z) <= 20 &&
        repaired.HasValue && Vector3.Distance(intact.Value, repaired.Value) < 0.01f &&
        (!breached.HasValue || Math.Abs(breached.Value.Z - intact.Value.Z) > 20));
    Console.WriteLine($"Intact={intact}; breached={breached}; repaired={repaired}");
    if (testLedge) Console.WriteLine($"Intact/breached/repaired ledge: {(pass ? "PASS" : "FAIL")}");
    Vector3 crossingCenter = new(center.X, center.Y, center.Z - extents.Z + 28);
    Vector3? crossingStart = null, crossingEnd = null;
    states.SetState(keepId, componentId, true);
    for (int degrees = 0; degrees < 180 && !crossingStart.HasValue; degrees += 5)
    {
        float angle = degrees * MathF.PI / 180;
        Vector3 direction = new(MathF.Cos(angle), MathF.Sin(angle), 0);
        Vector3 start = crossingCenter - direction * 220, end = crossingCenter + direction * 220;
        var a = query.FindClosestPoint(start, new(16, 16, 64), filter);
        var b = query.FindClosestPoint(end, new(16, 16, 64), filter);
        if (!a.HasValue || !b.HasValue || !query.HasLineOfSight(a.Value, b.Value, RecastCoords.DefaultHalfExtents, filter)) continue;
        states.SetState(keepId, componentId, false);
        bool blocked = !query.HasLineOfSight(a.Value, b.Value, RecastCoords.DefaultHalfExtents, filter);
        states.SetState(keepId, componentId, true);
        if (blocked) { crossingStart = a; crossingEnd = b; }
    }
    bool crossingPass = crossingStart.HasValue;
    if (crossingStart is Vector3 routeStart && crossingEnd is Vector3 routeEnd)
    {
        Vector3[] nodes = new Vector3[DetourNavMeshQuery.MAX_POLY];
        EDtPolyFlags[] flags = new EDtPolyFlags[nodes.Length];
        var route = query.PathStraight(routeStart, routeEnd, RecastCoords.DefaultHalfExtents,
            filter, EDtStraightPathOptions.DT_STRAIGHTPATH_ALL_CROSSINGS, nodes, flags);
        crossingPass &= route.Success && !route.Partial && !route.BufferTooSmall && route.PointCount >= 2;
        for (int i = 1; i < route.PointCount; i++)
            crossingPass &= query.HasLineOfSight(nodes[i - 1], nodes[i], RecastCoords.DefaultHalfExtents, filter);
        Console.WriteLine($"Breach path: {crossingStart} -> {crossingEnd}, nodes={route.PointCount}, status={route.Status}");
        states.SetState(keepId, componentId, false);
        crossingPass &= !query.HasLineOfSight(routeStart, routeEnd, RecastCoords.DefaultHalfExtents, filter);
    }
    Console.WriteLine($"Breach corridor, straight nodes, LOS and repaired blocking: {(crossingPass ? "PASS" : "FAIL")}");
    pass &= crossingPass;

    var catalog = System.Text.Json.JsonSerializer.Deserialize<KeepWallTileStates.Catalog>(
        File.ReadAllText(Path.ChangeExtension(navPath, ".keepstates.json")))!;
    var neighbors = catalog.Tiles.Where(t => t.Walls.Contains(new(keepId, componentId)))
        .SelectMany(t => t.Walls).Where(w => w != new KeepWallTileStates.Wall(keepId, componentId)).Distinct().ToArray();
    bool neighborPass = true;
    foreach (var neighbor in neighbors)
    {
        states.SetState(neighbor.Keep, neighbor.Component, true);
        neighborPass &= CurrentFloor() == intact;
        if (crossingStart.HasValue && crossingEnd.HasValue)
            neighborPass &= !query.HasLineOfSight(crossingStart.Value, crossingEnd.Value, RecastCoords.DefaultHalfExtents, filter);
        states.SetState(neighbor.Keep, neighbor.Component, false);
    }
    Console.WriteLine($"Independent state of {neighbors.Length} tile-sharing neighbors: {(neighborPass ? "PASS" : "FAIL")}");
    pass &= neighborPass;

    Vector3? farPoint = query.FindClosestPoint(position + new Vector3(-3000, -3000, 0), new(512, 512, 4096), filter);
    bool unrelatedPass = farPoint.HasValue;
    if (farPoint is Vector3 far)
    {
        query.TryGetPolyAt(far, new(3, 3, 32), filter, out ulong beforeRef, out Vector3 beforePoint);
        mesh.UpdateFlags([beforeRef], 0, EDtPolyFlags.BlockingDoor);
        states.SetState(keepId, componentId, true);
        query.TryGetPolyAt(far, new(3, 3, 32), unrestrictedFilter(), out ulong afterRef, out Vector3 afterPoint);
        Vector3[] vertices = new Vector3[12];
        bool foundPoly = query.TryGetPolyVertices(beforeRef, vertices, out _, out EDtPolyFlags preservedFlags);
        unrelatedPass &= beforeRef == afterRef && beforePoint == afterPoint &&
            foundPoly && (preservedFlags & EDtPolyFlags.BlockingDoor) != 0;
        mesh.UpdateFlags([beforeRef], EDtPolyFlags.BlockingDoor, 0);
        states.SetState(keepId, componentId, false);
    }
    Console.WriteLine($"Unrelated floor, polygon reference and blocking flags: {(unrelatedPass ? "PASS" : "FAIL")}");
    pass &= unrelatedPass;

    bool rollbackPass = false;
    try { states.SetState(keepId, componentId, true, () => throw new InvalidOperationException("Injected door-refresh failure")); }
    catch (InvalidOperationException) { rollbackPass = CurrentFloor() == intact; }
    bool invalidPass = false;
    try { mesh.ReplaceTiles([0]); }
    catch (InvalidDataException) { invalidPass = CurrentFloor() == intact; }
    Console.WriteLine($"Failed refresh rollback and invalid tile rejection: {(rollbackPass && invalidPass ? "PASS" : "FAIL")}");
    pass &= rollbackPass && invalidPass;

    // Exercise cached queries while the mesh owner replaces native tiles. A
    // reader must never use its old query after the old mesh has been freed.
    var errors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
    Task[] readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
    {
        try
        {
            using var concurrentQuery = mesh.CreateQuery();
            for (int i = 0; i < 200; i++)
                concurrentQuery.FindClosestPoint(position, new(32, 32, 512), filter);
        }
        catch (Exception e) { errors.Enqueue(e); }
    })).ToArray();
    for (int i = 0; i < 20; i++) states.SetState(keepId, componentId, i % 2 == 0);
    Task.WaitAll(readers);
    bool concurrencyPass = errors.IsEmpty && CurrentFloor() == intact;
    Console.WriteLine($"Concurrent queries and 20 state transitions: {(concurrencyPass ? "PASS" : "FAIL")}");
    pass &= concurrencyPass;
    return pass ? 0 : 1;

    static EDtPolyFlags[] unrestrictedFilter() => [EDtPolyFlags.All, 0];
}
EDtPolyFlags[] claimFilter = [EDtPolyFlags.Door, 0];
EDtPolyFlags[] normalFilter = [EDtPolyFlags.All ^ EDtPolyFlags.Disabled, EDtPolyFlags.BlockingWall];
EDtPolyFlags[] unrestricted = [EDtPolyFlags.All, 0];
ulong[] refs = new ulong[128];
int count = query.GetPolysInBox(center, extents, claimFilter, refs);
if (count == 0 || count == refs.Length)
    throw new InvalidOperationException($"Claim query returned {count} polygons; missing or possibly truncated claim.");

Vector3? Floor(EDtPolyFlags[] filter) => query.FindClosestPointInBounds(
    position, new(-3, -3, -4096), new(3, 3, 20), filter);

Console.WriteLine($"Keep={keepId} component={componentId} world={position} claimedPolygons={count}");
Console.WriteLine($"Unrestricted floor={Floor(unrestricted)}");
var openStatus = mesh.UpdateFlags(refs.AsSpan(0, count), EDtPolyFlags.BlockingWall, 0);
if (!openStatus.Succeeded())
    throw new InvalidOperationException($"Could not apply breached flags: {openStatus}");
Vector3? breachedFloor = Floor(normalFilter);
var closedStatus = mesh.UpdateFlags(refs.AsSpan(0, count), 0, EDtPolyFlags.BlockingWall);
if (!closedStatus.Succeeded())
    throw new InvalidOperationException($"Could not apply intact flags: {closedStatus}");
Vector3? intactFloor = Floor(normalFilter);
Vector3? roof = query.FindClosestPointInBounds(position, new(-3, -3, 20), new(3, 3, 4096), normalFilter);
bool standingSurfaceExists = intactFloor.HasValue && Math.Abs(intactFloor.Value.Z - position.Z) <= 20;
Console.WriteLine($"Breached floor={breachedFloor}; intact floor={intactFloor}; roof={roof}");
Console.WriteLine($"Intact standing surface: {(standingSurfaceExists ? "PASS" : "FAIL")}");
return standingSurfaceExists ? 0 : 1;
