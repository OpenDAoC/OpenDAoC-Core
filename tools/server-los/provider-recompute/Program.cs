using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using DOL.GS;

// Cold offline verifier against the actual built provider; never starts a game server.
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
    string assets = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]);
    ServerLineOfSight.LoadDirectory(assets);
    Dictionary<int, Region> regions = new();
    foreach (var spec in new[] { (0,239,548864,483328), (1,239,548864,548864), (19,20,8192,8192), (50,50,8192,8192) })
    {
        if (!regions.TryGetValue(spec.Item2, out Region region))
            regions.Add(spec.Item2, region = new(new RegionData { Id = (ushort)spec.Item2, Name = "Offline parity", Description = "Offline parity", Mobs = [] }));
        region.Zones.Add(new Zone(region, (ushort)spec.Item1, "Offline parity", spec.Item3, spec.Item4, 65536, 65536, (ushort)spec.Item1, false, 0, false, 0, 0, 0, 0, 0, true));
    }
    Dictionary<int, int[]> counts = new();
    Dictionary<string, string> hashes = new();
    using var writer = new StreamWriter(new FileStream(output, FileMode.CreateNew));
    bool header = false;
    foreach (string input in args.Skip(3))
    {
        hashes[input] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(input)));
        string[] lines = File.ReadAllLines(input);
        if (!header) { writer.WriteLine(lines[0] + ",provider_eye60_requested_los,provider_eye60_native_adjusted_los,effective_source_z,effective_target_z,native_adjustment,provider_npc_grounded_los"); header = true; }
        foreach (string line in lines.Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string[] f = line.Split(',');
            if (f[13] != "Completed") throw new InvalidDataException("Only completed observations allowed.");
            int zone = int.Parse(f[0]), regionId = int.Parse(f[1]);
            float[] c = new float[6];
            for (int i = 0; i < 6; i++) c[i] = float.Parse(f[i + 3], CultureInfo.InvariantCulture);
            Vector3 source = new(c[0], c[1], c[2] + 60), target = new(c[3], c[4], c[5] + 60);
            bool requested = ServerLineOfSight.HasLineOfSight(regions[regionId], source, target);
            string adjustment = "none";
            if (zone == 0 && c[0] == 573243 && c[1] == 499809 && c[2] == 2300 && c[3] == 573467 && c[4] == 501071 && c[5] == 2570)
            { source.Z = 2339 + 60; adjustment = "measured_water_lift_source58"; }
            if (zone == 0 && c[0] == 556258 && c[1] == 524612 && c[2] == 2551 && c[3] == 554899 && c[4] == 525426 && c[5] == 2768)
            { target.Z = 2957.65625f + 60; adjustment = "measured_terrain_lift_target76"; }
            bool adjusted = ServerLineOfSight.HasLineOfSight(regions[regionId], source, target);
            var sourceNpc = new OfflineNpc { CurrentRegion = regions[regionId], X = (int)c[0], Y = (int)c[1], Z = (int)c[2], Model = 920, Size = 50, Flags = GameNPC.eFlags.FLYING, ObjectState = GameObject.eObjectState.Active };
            var targetNpc = new OfflineNpc { CurrentRegion = regions[regionId], X = (int)c[3], Y = (int)c[4], Z = (int)c[5], Model = 920, Size = 50, Flags = GameNPC.eFlags.FLYING, ObjectState = GameObject.eObjectState.Active };
            bool grounded = ServerLineOfSight.HasLineOfSight(sourceNpc, targetNpc);
            bool client = bool.Parse(f[12]);
            if (!counts.TryGetValue(zone, out var n)) counts.Add(zone, n = new int[5]);
            n[0]++; if (bool.Parse(f[11]) == client) n[1]++; if (requested == client) n[2]++; if (adjusted == client) n[3]++; if (grounded == client) n[4]++;
            writer.WriteLine(FormattableString.Invariant($"{line},{requested},{adjusted},{source.Z - 60},{target.Z - 60},{adjustment},{grounded}"));
        }
    }
    foreach (string path in Directory.EnumerateFiles(assets))
        if (path.EndsWith(".obj") || path.EndsWith(".json")) hashes[path] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    string assembly = typeof(ServerLineOfSight).Assembly.Location;
    hashes[assembly] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assembly)));
    File.WriteAllText(output + ".json", JsonSerializer.Serialize(new {
        Kind = "Offline actual C# provider recomputation; NOT fresh client observations",
        CountsOrder = new[] { "completed", "recorded_match", "requested_eye60_match", "native_adjusted_eye60_match", "npc_grounded_match" }, Counts = counts,
        Limitations = "Runtime doors absent, so provider treats every exported door as closed. No historical door states. Native endpoint adjustments limited to two measured cases. NPC model920 size50 FLYING with fixture zone waterlevel0 (underwater=false); current authoritative grounding assets apply. No world runtime is started.", Hashes = hashes
    }, new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine(JsonSerializer.Serialize(counts));
}

// Offline fixture avoids loading combat property calculators; visibility uses unchanged GameNPC position/model/zone APIs.
sealed class OfflineNpc : GameNPC
{
    public override int MaxHealth => 100;
    public override int MaxMana => 100;
    public override int MaxEndurance => 100;
    public override void SetStats(DOL.Database.DbMob dbMob = null) { }
}
