using System.Globalization;
using System.Numerics;
using System.Text;
using OpenDAoC.Pathing;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: keep-wall-navmesh-probe <zone.nav> <output.html> [wallX wallY wallZ heading playerX playerY playerZ]");
    return 2;
}

string navPath = Path.GetFullPath(args[0]);
string outputPath = Path.GetFullPath(args[1]);
float[] values = args.Length >= 9
    ? args.Skip(2).Take(7).Select(float.Parse).ToArray()
    : [649217, 583114, 7072, 0, 649303, 583039, 7008];

Vector3 wall = new(values[0], values[1], values[2]);
int heading = (int)values[3];
Vector3 player = new(values[4], values[5], values[6]);
string claimsPath = Path.ChangeExtension(navPath, ".keepwalls");
string[] claimValues = File.ReadLines(claimsPath)
    .Select(line => line.Split(','))
    .Single(parts => parts[0] == "75" && parts[1] == "12");
Vector3 claimCenter = new(float.Parse(claimValues[2]), float.Parse(claimValues[3]), float.Parse(claimValues[4]));
Vector3 extents = new(float.Parse(claimValues[5]), float.Parse(claimValues[6]), float.Parse(claimValues[7]));
Vector3 crossingCenter = new(claimCenter.X, claimCenter.Y, claimCenter.Z - extents.Z + 28f);
Vector3 crossingStart = crossingCenter + (heading % 2 == 0 ? new Vector3(-140, 0, 0) : new Vector3(0, -140, 0));
Vector3 crossingEnd = crossingCenter + (heading % 2 == 0 ? new Vector3(140, 0, 0) : new Vector3(0, 140, 0));
EDtPolyFlags[] all = [EDtPolyFlags.All ^ EDtPolyFlags.Disabled, 0];
EDtPolyFlags[] keepWallClaim = [EDtPolyFlags.Door, 0];

using DetourNavMesh mesh = DetourNavMesh.TryLoad(navPath)
    ?? throw new InvalidOperationException($"Could not load {navPath}");
using DetourNavMeshQuery query = mesh.CreateQuery();

Span<ulong> refs = stackalloc ulong[128];
int count = query.GetPolysInBox(claimCenter, extents, keepWallClaim, refs);
query.TryGetPolyAt(player, new Vector3(3, 3, 20), all, out ulong floorRef, out Vector3 floorPoint);
bool floorWasClaimed = refs[..count].Contains(floorRef);
bool breachedCrossingHasLos = query.HasLineOfSight(crossingStart, crossingEnd, new Vector3(32, 32, 64), all);

EDtPolyFlags[] serverDefault = [EDtPolyFlags.All ^ EDtPolyFlags.Disabled, EDtPolyFlags.BlockingWall];
mesh.UpdateFlags(refs[..count], 0, EDtPolyFlags.BlockingWall);
Vector3? floorWithIntactWall = query.FindClosestPointInBounds(
    player, new Vector3(-3, -3, -1000), new Vector3(3, 3, 20), serverDefault);
bool intactCrossingHasLos = query.HasLineOfSight(crossingStart, crossingEnd, new Vector3(32, 32, 64), serverDefault);
mesh.UpdateFlags(refs[..count], EDtPolyFlags.BlockingWall, 0);

List<(ulong Ref, Vector3[] Vertices, EDtPolyFlags Flags)> polygons = [];
Vector3[] vertexBuffer = new Vector3[12];
for (int i = 0; i < count; ++i)
{
    Span<Vector3> vertices = vertexBuffer;
    if (query.TryGetPolyVertices(refs[i], vertices, out int vertexCount, out EDtPolyFlags flags))
        polygons.Add((refs[i], vertices[..vertexCount].ToArray(), flags));
}

float minX = Math.Min(claimCenter.X - extents.X, polygons.SelectMany(p => p.Vertices).Min(v => v.X)) - 40;
float maxX = Math.Max(claimCenter.X + extents.X, polygons.SelectMany(p => p.Vertices).Max(v => v.X)) + 40;
float minY = Math.Min(claimCenter.Y - extents.Y, polygons.SelectMany(p => p.Vertices).Min(v => v.Y)) - 40;
float maxY = Math.Max(claimCenter.Y + extents.Y, polygons.SelectMany(p => p.Vertices).Max(v => v.Y)) + 40;

string Points(IEnumerable<Vector3> verts) => string.Join(' ', verts.Select(v => $"{v.X},{maxY - v.Y}"));
StringBuilder shapes = new();
foreach (var poly in polygons)
{
    bool isFloor = poly.Ref == floorRef;
    shapes.AppendLine($"<polygon points=\"{Points(poly.Vertices)}\" class=\"{(isFloor ? "floor" : "claimed")}\"><title>poly {poly.Ref} flags {poly.Flags}{(isFloor ? " — PLAYER FLOOR, CLAIMED BY WALL" : "")}</title></polygon>");
}

float boxY = maxY - (claimCenter.Y + extents.Y);
string html = $$"""
<!doctype html><meta charset="utf-8"><title>Keep wall polygon claim</title>
<style>body{margin:0;background:#15171a;color:#eee;font:16px system-ui}.panel{position:fixed;z-index:2;margin:16px;padding:14px;background:#111d;border:1px solid #777;border-radius:8px}svg{width:100vw;height:100vh}.claimed{fill:#e5393588;stroke:#ff6b6b;stroke-width:3}.floor{fill:#ffd600cc;stroke:white;stroke-width:6}.box{fill:none;stroke:#00e5ff;stroke-width:5;stroke-dasharray:14 8}.player{fill:#7cff6b;stroke:#fff;stroke-width:3}text{fill:white;font-size:18px}</style>
<div class="panel"><b>Keep-wall runtime claim</b><br>Red = polygons claimed BlockingWall<br>Yellow = your courtyard floor polygon<br>Cyan = GetPolysInBox search volume<br>Green = player at {{player.X:0}}, {{player.Y:0}}, {{player.Z:0}}<br><b>{{count}} polygons claimed; floor ref {{floorRef}}</b></div>
<svg viewBox="{{minX}} {{maxY-maxY}} {{maxX-minX}} {{maxY-minY}}" preserveAspectRatio="xMidYMid meet">
{{shapes}}
<rect class="box" x="{{claimCenter.X-extents.X}}" y="{{boxY}}" width="{{extents.X*2}}" height="{{extents.Y*2}}"/>
<circle class="player" cx="{{player.X}}" cy="{{maxY-player.Y}}" r="10"/><text x="{{player.X+14}}" y="{{maxY-player.Y-14}}">YOU</text></svg>
""";

Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
File.WriteAllText(outputPath, html);
Console.WriteLine($"Wrote {outputPath}");
Console.WriteLine($"Claimed polygons: {count}; player floor: {floorRef}; floor point: {floorPoint}");
Console.WriteLine($"Player floor claimed: {floorWasClaimed}; floor with intact wall: {floorWithIntactWall}");
Console.WriteLine($"Intact crossing LOS: {intactCrossingHasLos}");
Console.WriteLine($"Breached crossing LOS: {breachedCrossingHasLos} ({crossingStart} -> {crossingEnd})");
return count > 0 && !floorWasClaimed && floorWithIntactWall.HasValue && !intactCrossingHasLos && breachedCrossingHasLos ? 0 : 1;
