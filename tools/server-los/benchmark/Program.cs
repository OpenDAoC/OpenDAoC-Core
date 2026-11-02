using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using DOL.GS;

string runtime = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (_, name) => {
    string path = Path.Combine(runtime, name.Name + ".dll");
    if (!File.Exists(path)) path = Path.Combine(Path.GetDirectoryName(runtime)!, name.Name + ".dll");
    return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
};
Run(args);

[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
static void Run(string[] args)
{
    ServerLineOfSight.LoadDirectory(Path.GetFullPath(args[1]));
    if (args[2] == "--validate")
    {
        string report = JsonSerializer.Serialize(new { loadedZones=ServerLineOfSight.LoadedZoneCount, managedBytes=GC.GetTotalMemory(true), workingSetBytes=Environment.WorkingSet, validatedUtc=DateTime.UtcNow });
        File.WriteAllText(args[3], report);
        Console.WriteLine(report);
        return;
    }
    var results = new List<object>();
    foreach (var spec in new[] { (0,239,548864,483328), (1,239,548864,548864), (19,20,8192,8192), (50,50,8192,8192) })
    {
        var region = new Region(new RegionData { Id = (ushort)spec.Item2, Name = "Benchmark", Description = "Offline", Mobs = [] });
        region.Zones.Add(new Zone(region, (ushort)spec.Item1, "Benchmark", spec.Item3, spec.Item4, 65536, 65536, (ushort)spec.Item1, false, 0, false, 0, 0, 0, 0, 0, true));
        var pairs = new List<(GameNPC,GameNPC)>();
        string input = Path.Combine(args[2], $"parity-zone{spec.Item1:000}-first100-valid.csv");
        foreach (string line in File.ReadLines(input).Skip(1))
        {
            string[] f = line.Split(',');
            GameNPC Make(int offset) => new OfflineNpc { CurrentRegion = region, X=int.Parse(f[offset]), Y=int.Parse(f[offset+1]), Z=int.Parse(f[offset+2]), Model=920, Size=50, Flags=GameNPC.eFlags.FLYING, ObjectState=GameObject.eObjectState.Active };
            pairs.Add((Make(3),Make(6)));
        }
        int sink = 0;
        bool moving = args.Length > 4 && args[4] == "moving";
        int[] sourceX = pairs.Select(p => p.Item1.X).ToArray(), targetX = pairs.Select(p => p.Item2.X).ToArray();
        bool Query(int i)
        {
            int index = i % pairs.Count;
            var p = pairs[index];
            if (moving)
            {
                int offset = (i / pairs.Count) % 257;
                p.Item1.X = sourceX[index] + offset;
                p.Item2.X = targetX[index] + offset;
            }
            return ServerLineOfSight.HasLineOfSight(p.Item1, p.Item2);
        }
        string answers = string.Concat(pairs.Select(p => ServerLineOfSight.HasLineOfSight(p.Item1,p.Item2) ? '1' : '0'));
        for (int i=0;i<200000;i++) if(Query(i)) sink++;
        const int count=200000;
        long[] ticks=new long[count];
        long allocated=GC.GetAllocatedBytesForCurrentThread();
        ulong answerDigest = 14695981039346656037ul;
        long totalStart=Stopwatch.GetTimestamp();
        for(int i=0;i<count;i++)
        {
            long start=Stopwatch.GetTimestamp();
            bool visible = Query(i);
            ticks[i]=Stopwatch.GetTimestamp()-start;
            if (visible) sink++;
            answerDigest = (answerDigest ^ (visible ? 1ul : 0ul)) * 1099511628211ul;
        }
        long total=Stopwatch.GetTimestamp()-totalStart;
        allocated=GC.GetAllocatedBytesForCurrentThread()-allocated;
        Array.Sort(ticks);
        double Us(long t)=>t*1000000.0/Stopwatch.Frequency;
        results.Add(new { zone=spec.Item1, distinctRays=moving ? pairs.Count * 257 : pairs.Count, workload=moving ? "moving" : "stationary", checks=count, answers, answerDigest, medianUs=Us(ticks[count/2]), p95Us=Us(ticks[(int)(count*.95)]), p99Us=Us(ticks[(int)(count*.99)]), maxObservedUs=Us(ticks[^1]), meanIncludingTimingUs=Us(total)/count, allocatedBytesPerCheck=(double)allocated/count, sink });
    }
    string assembly=typeof(ServerLineOfSight).Assembly.Location;
    var assetHashes = new Dictionary<string,string>();
    foreach (string path in Directory.EnumerateFiles(args[1]))
        assetHashes[Path.GetFileName(path)] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    string json=JsonSerializer.Serialize(new { measuredUtc=DateTime.UtcNow, framework=System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, processorCount=Environment.ProcessorCount, providerSha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assembly))), assetHashes, notes="Warm offline NPC-to-NPC actual provider, 100 historical geometry rays per zone (not all gameplay-valid), 200k warmups and 200k timed calls per zone. Door objects absent: exported doors closed. Single thread on local workstation; scheduling and timestamp overhead included; no live server load simulation.", results },new JsonSerializerOptions{WriteIndented=true});
    File.WriteAllText(args[3],json);
    Console.WriteLine(json);
}
sealed class OfflineNpc : GameNPC
{
    public override int MaxHealth=>100;
    public override int MaxMana=>100;
    public override int MaxEndurance=>100;
    public override void SetStats(DOL.Database.DbMob dbMob=null) { }
}
