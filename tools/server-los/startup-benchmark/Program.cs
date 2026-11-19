using System.Collections;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

if (args.Length is < 2 or > 3 || (args.Length == 3 && args[2] != "--verify-rays"))
{
    Console.Error.WriteLine("Usage: StartupBenchmark <server-runtime-directory> <collision-directory> [--verify-rays]");
    return 1;
}

string runtime = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    string path = Path.Combine(runtime, name.Name + ".dll");
    return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
};
var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(runtime, "GameServer.dll"));
var core = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(runtime, "CoreBase.dll"));
TextWriter output = Console.Out;
try
{
    Console.SetOut(TextWriter.Null);
    core.GetType("DOL.Logging.LoggerManager", throwOnError: true)!
        .GetMethod("InitializeWithExplicitLibrary")!.Invoke(null,
            [null, Enum.Parse(core.GetType("DOL.Logging.LogLibrary", throwOnError: true)!, "None")]);
}
finally { Console.SetOut(output); }
var provider = assembly.GetType("DOL.GS.ServerLineOfSight", throwOnError: true)!;
long allocated = GC.GetTotalAllocatedBytes(true);
var watch = Stopwatch.StartNew();
provider.GetMethod("LoadDirectory")!.Invoke(null, [Path.GetFullPath(args[1])]);
watch.Stop();
allocated = GC.GetTotalAllocatedBytes(true) - allocated;
long retained = GC.GetTotalMemory(true);
int rays = 0;
int cachedZones = 0;
ulong digest = 14695981039346656037ul;
if (args.Length == 3)
{
    const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
    object assets = provider.GetField("_assets", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
    var geometry = (IDictionary)assets.GetType().GetProperty("Geometry")!.GetValue(assets)!;
    var zones = new SortedDictionary<ushort, object>();
    foreach (DictionaryEntry zone in geometry) zones.Add((ushort)zone.Key, zone.Value!);
    foreach (var zone in zones)
    {
        object mesh = zone.Value.GetType().GetProperty("StaticMesh")!.GetValue(zone.Value)!;
        Type type = mesh.GetType();
        if (type.GetProperty("LoadedFromCache", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(mesh) is true)
            cachedZones++;
        var intersects = type.GetMethod("Intersects")!.CreateDelegate<Func<Vector3, Vector3, bool>>(mesh);
        Array nodes = (Array)type.GetField("_nodes", fields)!.GetValue(mesh)!;
        Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
        void Include(object bounds)
        {
            min = Vector3.Min(min, (Vector3)bounds.GetType().GetField("Min")!.GetValue(bounds)!);
            max = Vector3.Max(max, (Vector3)bounds.GetType().GetField("Max")!.GetValue(bounds)!);
        }
        if (nodes.Length > 0)
        {
            object root = nodes.GetValue(0)!;
            Include(root.GetType().GetProperty("Bounds")!.GetValue(root)!);
        }
        object terrain = type.GetField("_terrain", fields)!.GetValue(mesh);
        if (terrain != null) Include(terrain.GetType().GetField("_bounds", fields)!.GetValue(terrain)!);
        var random = new Random(437012 + zone.Key);
        Vector3 Point() => min - Vector3.One + (max - min + new Vector3(2)) * new Vector3(random.NextSingle(), random.NextSingle(), random.NextSingle());
        void Check(Vector3 start, Vector3 end)
        {
            digest = (digest ^ (intersects(start, end) ? 1ul : 0ul)) * 1099511628211ul;
            rays++;
        }
        for (int i = 0; i < 256; i++)
        {
            Vector3 start = Point(), end = Point();
            Check(start, end);
            Check(end, start);
        }
    }
}
Console.WriteLine(JsonSerializer.Serialize(new
{
    elapsedMilliseconds = watch.Elapsed.TotalMilliseconds,
    loadedZones = provider.GetProperty("LoadedZoneCount")!.GetValue(null),
    allocatedBytes = allocated,
    retainedBytes = retained,
    verifiedRays = rays,
    cachedZones = rays == 0 ? (int?)null : cachedZones,
    collisionDigest = rays == 0 ? null : digest.ToString("x16"),
    processors = Environment.ProcessorCount,
    serverGc = System.Runtime.GCSettings.IsServerGC,
    framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
}));
return 0;
