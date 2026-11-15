using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using CEM.Client;
using MNL;
using OpenTK;

// Offline extraction with an explicit server collision policy, independent of client rendering.
// Never execute this on the server's gameplay path.
internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 1 && args[0] == "--keep-self-test") { KeepExporter.SelfTest(); return 0; }
            if (args.Length == 1 && args[0] == "--patch-self-test") { NifScenePatches.SelfTest(); return 0; }
            if (args.Length == 1 && args[0] == "--routing-self-test") { Exporter.RoutingSelfTest(); return 0; }
            if (args.Length == 1 && args[0] == "--empty-csv-self-test") { Assets.EmptyCsvSelfTest(); return 0; }
            if (args.Length != 3)
                throw new ArgumentException("Usage: Blackthorn.ServerLos.Export <client-directory> <zone-id|--keeps> <new-output-directory>");
            bool keeps = args[1] == "--keeps";
            int zoneId = keeps ? 0 : int.Parse(args[1], CultureInfo.InvariantCulture);
            string output = Path.GetFullPath(args[2]);
            if (Directory.Exists(output))
                throw new IOException("Output directory already exists; choose a new directory.");
            Directory.CreateDirectory(output);
            var assets = new Assets(args[0], Path.Combine(output, "extracted"));
            if (keeps) return new KeepExporter(assets, output).Run() ? 0 : 2;
            var exporter = new Exporter(assets, zoneId, output);
            return exporter.Run() ? 0 : 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.ToString());
            return 1;
        }
    }
}

internal sealed class Assets
{
    internal static void EmptyCsvSelfTest()
    {
        string root = Path.Combine(Path.GetTempPath(), "los-empty-csv-" + Guid.NewGuid().ToString("N"));
        string client = Path.Combine(root, "client");
        Directory.CreateDirectory(client);
        try
        {
            string csv = Path.Combine(client, "csv103.mpk");
            File.WriteAllBytes(csv, []);
            File.WriteAllText(Path.Combine(client, "fallback.csv"), "verified fallback");
            var assets = new Assets(client, Path.Combine(root, "extracted"));
            string fallback = assets.Find("csv103.mpk/fixtures.csv", "fallback.csv");
            if (fallback == null || File.ReadAllText(fallback) != "verified fallback")
                throw new Exception("Empty CSV archive prevented fallback");
            if (assets.Find("csv103.mpk/missing.csv") != null)
                throw new Exception("Missing required payload was fabricated");
            File.WriteAllText(csv, "invalid archive");
            bool rejected = false;
            try { assets.Find("csv103.mpk/fixtures.csv", "fallback.csv"); }
            catch (InvalidDataException) { rejected = true; }
            if (!rejected) throw new Exception("Nonempty corrupt CSV archive was skipped");
            File.WriteAllBytes(Path.Combine(client, "dat103.mpk"), []);
            rejected = false;
            try { assets.Find("dat103.mpk/terrain.pcx", "fallback.csv"); }
            catch (InvalidDataException) { rejected = true; }
            if (!rejected) throw new Exception("Empty mandatory DAT archive was skipped");
            Console.WriteLine("Empty CSV self-test: 4 checks passed, including canonical tiny-mpk corruption rejection.");
        }
        finally
        {
            string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            if (!string.Equals(Directory.GetParent(Path.GetFullPath(root))?.FullName, temp, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Self-test directory escaped temporary directory");
            Directory.Delete(root, recursive: true);
        }
    }

    private readonly string _client, _cache;
    private readonly Dictionary<string, string> _archives = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, string> InputHashes = new(StringComparer.OrdinalIgnoreCase);
    public Assets(string client, string cache)
    {
        _client = Path.GetFullPath(client);
        _cache = cache;
        if (!Directory.Exists(_client))
            throw new DirectoryNotFoundException($"Client directory does not exist: {_client}");
    }

    public string Find(params string[] candidates)
    {
        foreach (string candidate in candidates)
        {
            string path = Path.GetFullPath(Path.Combine(_client, candidate));
            if (!path.StartsWith(_client + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Asset path escapes client directory.");
            string[] segments = candidate.Replace('\\', '/').Split('/');
            int archiveIndex = Array.FindIndex(segments, s => s.EndsWith(".mpk", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".npk", StringComparison.OrdinalIgnoreCase));
            if (archiveIndex >= 0)
            {
                string archive = Path.Combine(_client, Path.Combine(segments[..(archiveIndex + 1)]));
                if (!File.Exists(archive))
                    continue;
                // Some zone CSV overrides are zero-byte placeholders (e.g. Gotar).
                // They supply no members; keep looking in DAT. Nonempty archives
                // and required DAT archives must still pass canonical validation.
                if (new FileInfo(archive).Length == 0 && Regex.IsMatch(Path.GetFileName(archive), @"^csv[0-9]{3}\.mpk$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                {
                    InputHashes[Path.GetRelativePath(_client, archive)] = Convert.ToHexString(SHA256.HashData(Array.Empty<byte>()));
                    continue;
                }
                if (!_archives.TryGetValue(archive, out string extracted))
                {
                    string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(archive)));
                    InputHashes[Path.GetRelativePath(_client, archive)] = hash;
                    extracted = ExtractArchive(archive, hash);
                    _archives.Add(archive, extracted);
                }
                string member = Path.Combine(segments[(archiveIndex + 1)..]);
                path = Path.GetFullPath(Path.Combine(extracted, member));
                if (!path.StartsWith(extracted + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Archive member path escapes extraction directory.");
            }
            if (File.Exists(path))
            {
                if (archiveIndex < 0)
                    InputHashes[candidate] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                return path;
            }
        }
        return null;
    }

    private string ExtractArchive(string archive, string hash)
    {
        string extracted = Path.Combine(_cache, hash);
        Directory.CreateDirectory(extracted);
        string root = Path.GetFullPath(extracted).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        try
        {
            TinyMPK mpk = TinyMPK.FromFile(archive);
            foreach (MPKFileEntry entry in mpk.Files)
            {
                string member = entry.Name.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
                string destination = Path.GetFullPath(Path.Combine(extracted, member));
                if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Archive member escapes extraction directory: {entry.Name}");
                string parent = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(parent))
                    Directory.CreateDirectory(parent);
                File.WriteAllBytes(destination, entry.Data);
            }
            return extracted;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"tiny-mpk rejected {archive}: {ex.Message}", ex);
        }
    }

    public string[] Enumerate(string directory, string pattern)
    {
        string path = Path.GetFullPath(Path.Combine(_client, directory));
        if (!path.StartsWith(_client + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Asset directory escapes client directory.");
        return Directory.Exists(path)
            ? Directory.GetFiles(path, pattern).Select(file => Path.GetRelativePath(_client, file)).Order(StringComparer.OrdinalIgnoreCase).ToArray()
            : Array.Empty<string>();
    }
}

internal sealed class Exporter
{
    private readonly Assets _assets;
    private readonly int _zoneId;
    private readonly string _output;
    private string[] _addons;
    private float _offsetX, _offsetY;
    private readonly List<string> _errors = new();
    private readonly Dictionary<int, NiFile> _nifs = new();
    private readonly Dictionary<int, ObjWriter> _doors = new();
    private ObjWriter _static;
    private int[,] _height;
    private int _zoneType;

    public Exporter(Assets assets, int zoneId, string output) => (_assets, _zoneId, _output) = (assets, zoneId, output);

    public bool Run()
    {
        try
        {
            string zonesPath = _assets.Find("zones/zones.mpk/zones.dat") ?? throw new FileNotFoundException("zones.dat missing.");
            var zones = Ini(zonesPath);
            var zone = zones[$"zone{_zoneId:D3}"];
            int regionId = int.Parse(zone["region"]);
            var region = zones[$"region{regionId:D3}"];
            if (region.ContainsKey("phousing"))
                throw new NotSupportedException($"Housing region {regionId} requires runtime house geometry; static client assets cannot provide complete LoS coverage.");
            string addon = region.ContainsKey("phousing") ? "phousing" : region.ContainsKey("frontiers") ? "frontiers" : region.ContainsKey("tutorial") ? "tutorial" : "";
            _addons = new[] { "newtowns", addon, "" }.Distinct().ToArray();
            _zoneType = zone.TryGetValue("type", out string type) ? int.Parse(type) : 0;
            if (zone.TryGetValue("proxy_zone", out string proxy) && proxy != "0")
                throw new NotSupportedException("Proxy zones require separate registration/geometry identity handling.");
            if (_zoneType == 0 && (zone["width"] != "8" || zone["height"] != "8"))
                throw new NotSupportedException("Only 8x8 outdoor sector grids are supported.");
            _offsetX = int.Parse(zone["region_offset_x"]) * 8192;
            _offsetY = int.Parse(zone["region_offset_y"]) * 8192;
            _static = new ObjWriter(Path.Combine(_output, $"zone{_zoneId:D3}.candidate.obj"));
            switch (_zoneType)
            {
                case 0: Terrain(); Fixtures(); break;
                case 1: City(); break;
                case 2: Dungeon("dungeon"); break;
                case 4: Dungeon("skycity"); break;
                default: throw new NotSupportedException($"Unknown zone type {_zoneType}.");
            }
        }
        catch (Exception ex) { _errors.Add(ex.Message); }
        finally
        {
            _static?.Dispose();
            foreach (var door in _doors.Values) door.Dispose();
        }
        bool complete = _errors.Count == 0;
        if (complete)
        {
            try
            {
                _ = DOL.GS.LosCollisionMesh.Load(Path.Combine(_output, $"zone{_zoneId:D3}.candidate.obj"));
                foreach (int id in _doors.Keys)
                    _ = DOL.GS.LosCollisionMesh.Load(Path.Combine(_output, $"door-{id}.candidate.obj"));
                if (_zoneType == 0)
                    _ = DOL.GS.ServerLosGrounding.Load(Path.Combine(_output, $"grounding-{_zoneId:D3}.json"));
            }
            catch (Exception ex) { _errors.Add($"Server collision mesh validation failed: {ex.Message}"); complete = false; }
        }
        File.WriteAllText(Path.Combine(_output, "export-diagnostics.json"), JsonSerializer.Serialize(new
        {
            complete, zoneId = _zoneId, zoneType = _zoneType, coordinates = "region XYZ -> OBJ XZY / 32", origin = new[] { _offsetX, _offsetY },
            staticTriangles = _static?.Triangles ?? 0,
            doors = _doors.ToDictionary(p => p.Key, p => p.Value.Triangles),
            errors = _errors, inputs = _assets.InputHashes
        }, new JsonSerializerOptions { WriteIndented = true }));
        if (complete)
        {
            string mesh = $"zone{_zoneId:D3}.obj";
            File.Move(Path.Combine(_output, $"zone{_zoneId:D3}.candidate.obj"), Path.Combine(_output, mesh));
            foreach (int id in _doors.Keys)
                File.Move(Path.Combine(_output, $"door-{id}.candidate.obj"), Path.Combine(_output, $"door-{id}.obj"));
            File.WriteAllText(Path.Combine(_output, $"zone{_zoneId:D3}.json"), JsonSerializer.Serialize(new
            {
                Complete = true, Version = 1, Coordinates = "recast-world-1/32", ZoneId = _zoneId, StaticMesh = mesh,
                Grounding = _zoneType == 0 ? $"grounding-{_zoneId:D3}.json" : null,
                Doors = _doors.Keys.Select(id => new { Id = id, ClosedMesh = $"door-{id}.obj", OpenMesh = (string)null }).ToArray(),
                Policy = _zoneType == 0 ? "blackthorn-outdoor-collision-v1" : "blackthorn-interior-collision-v1",
                PolicyDetails = "Actual terrain triangles; ground-snap to same triangles; collidable fixture collision branches with visible/full geometry fallback; no radius proxy; CEM indoor placement transforms; closed door subtree, open door absent; no water-plane/boundary additions. Not asserted bit-for-bit client parity.",
                SourceHashes = _assets.InputHashes
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        Console.WriteLine($"Export: {_static?.Triangles ?? 0} static triangles, {_doors.Count} door meshes. Complete={complete}; {_errors.Count} diagnostics. {_output}");
        return complete;
    }

    internal static string[] ZoneContainers(string name)
    {
        // Native 1.127 loads terrain images from DAT, then overlays sector.dat
        // from CSV (455093 / 455a24). The CSV scale factors also apply to DAT
        // images; treating sector.dat as DAT-only sinks zone 299's keep by 1104.
        return name.ToLowerInvariant() switch
        {
            "terrain.pcx" or "offset.pcx" or "water.pcx" => ["dat"],
            _ => ["csv", "dat"]
        };
    }

    internal static void RoutingSelfTest()
    {
        foreach(string name in new[]{"terrain.pcx","offset.pcx","water.pcx"})
            if(!ZoneContainers(name).SequenceEqual(new[]{"dat"}))throw new Exception("Terrain must use DAT: "+name);
        foreach(string name in new[]{"SECTOR.DAT","fixtures.csv","nifs.csv","dungeon.chunk","dungeon.place","skycity.prop","nifproxy.csv"})
            if(!ZoneContainers(name).SequenceEqual(new[]{"csv","dat"}))throw new Exception("Scene table routing: "+name);
        Console.WriteLine("Exporter routing self-test: 10 checks passed.");
    }

    private string ZoneFile(string name, bool required = true)
    {
        var candidates = new List<string>();
        foreach (string addon in _addons)
        foreach (string container in ZoneContainers(name))
            candidates.Add(Path.Combine(addon, "zones", $"zone{_zoneId:D3}", $"{container}{_zoneId:D3}.mpk", name));
        string path = _assets.Find(candidates.ToArray());
        if (path == null && required) throw new FileNotFoundException($"Missing zone payload {name}.");
        return path;
    }

    private NiFile ReadModel(string path, string name)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        var model = new NiFile(reader, name);
        if (!model.Loaded) throw new InvalidDataException($"NIF {name} did not load completely.");
        return model;
    }

    private void City()
    {
        // Derived from CEM ZoneExporter/City.cs: interior coordinate origin is fixed,
        // not offset again by the registry's containing zone rectangle.
        Matrix4 placement = Matrix4.CreateScale(-1, 1, 1) * Matrix4.CreateTranslation(32000, 32000, 8000);
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string addon in _addons)
        foreach (string file in _assets.Enumerate(Path.Combine(addon, "zones", $"zone{_zoneId:D3}", "nifs"), "*.npk"))
            files.TryAdd(Path.GetFileName(file), file);
        if (files.Count == 0) throw new FileNotFoundException("City has no NIF archives.");
        foreach (string file in files.Values)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            Match match = Regex.Match(name, "([0-9]+)", RegexOptions.CultureInvariant);
            if (!match.Success) throw new InvalidDataException($"City chunk has no numeric ID: {file}");
            string payload = _assets.Find(Path.Combine(file, name + ".nif")) ?? throw new FileNotFoundException($"Missing city NIF: {file}");
            ExportNif(ReadModel(payload, name), placement, int.Parse(match.Value), true);
        }
    }

    private void Dungeon(string prefix)
    {
        var proxies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string proxyPath = ZoneFile("nifproxy.csv", false);
        if (proxyPath != null)
            foreach (string line in File.ReadLines(proxyPath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string[] fields = line.Split(',');
                if (fields.Length != 3) throw new InvalidDataException("Malformed nifproxy.csv row.");
                proxies.Add(fields[0].Trim(), fields[1].Trim());
            }
        var models = new List<NiFile>();
        foreach (string line in File.ReadLines(ZoneFile(prefix + ".chunk")))
        {
            string name = line.Trim();
            if (name.Length == 0) throw new InvalidDataException("Empty dungeon chunk entry would shift placement IDs.");
            if (proxies.TryGetValue(name, out string replacement)) name = replacement;
            var candidates = new List<string>();
            foreach (string addon in _addons)
            foreach (string folder in new[] { "dnifs", "zones/dnifs", "zones/nifs", "nifs" })
            {
                candidates.Add(Path.Combine(addon, folder, name));
                candidates.Add(Path.Combine(addon, folder, Path.ChangeExtension(name, ".npk"), name));
            }
            string path = _assets.Find(candidates.ToArray()) ?? throw new FileNotFoundException($"Missing dungeon NIF {name}.");
            models.Add(ReadModel(path, name));
        }
        Matrix4[] parents = Place(ZoneFile(prefix + ".place"), models, null);
        string props = ZoneFile(prefix + ".prop", false);
        if (props != null) Place(props, models, parents);
    }

    private Matrix4[] Place(string path, List<NiFile> models, Matrix4[] parents)
    {
        var transforms = new List<Matrix4>();
        int placementId = 0;
        foreach (string line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string[] row = line.Split(',');
            if (row.Length < (parents == null ? 8 : 10)) throw new InvalidDataException($"Malformed placement row: {path}");
            int modelId = int.Parse(row[0], CultureInfo.InvariantCulture);
            if (modelId < 0 || modelId >= models.Count) throw new InvalidDataException($"Placement references invalid chunk {modelId}.");
            float angle = Float(row[4]);
            Vector3 axis = new(Float(row[5]), Float(row[6]), -Float(row[7]));
            if (angle != 0 && axis.LengthSquared == 0) throw new InvalidDataException("Nonzero rotation has zero axis.");
            Matrix4 placement = angle == 0 ? Matrix4.Identity : Matrix4.CreateFromAxisAngle(axis, angle);
            placement *= Matrix4.CreateTranslation(Float(row[1]), Float(row[2]), Float(row[3]));
            if (parents == null)
                placement = placement * Matrix4.CreateScale(-1, 1, 1) * Matrix4.CreateTranslation(32000, 32000, 16000);
            else
            {
                int parent = int.Parse(row[9], CultureInfo.InvariantCulture);
                if (parent < 0 || parent >= parents.Length) throw new InvalidDataException($"Invalid prop parent {parent}.");
                placement *= parents[parent];
            }
            transforms.Add(placement);
            // No source piece is skipped based on height or an ignore list.
            ExportNif(models[modelId], placement, placementId++, true);
        }
        return transforms.ToArray();
    }

    private void Terrain()
    {
        var sector = Ini(ZoneFile("sector.dat"))["terrain"];
        int scale = int.Parse(sector["scalefactor"]), offset = int.Parse(sector["offsetfactor"]);
        byte[,] terrain = Pcx.Read(ZoneFile("terrain.pcx")), offsets = Pcx.Read(ZoneFile("offset.pcx"));
        _height = new int[256, 256];
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 256; x++)
            _height[x, y] = checked(terrain[x, y] * scale + offsets[x, y] * offset);
        var vertices = new Vector3[257 * 257];
        for (int y = 0; y <= 256; y++)
        for (int x = 0; x <= 256; x++)
            vertices[y * 257 + x] = new Vector3(_offsetX + x * 256, _offsetY + y * 256, _height[Math.Min(x, 255), Math.Min(y, 255)]);
        var triangles = new List<(int, int, int)>();
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 256; x++)
        {
            int i = y * 257 + x;
            triangles.Add((i + 257, i + 1, i));
            triangles.Add((i + 257, i + 258, i + 1));
        }
        _static.Write("terrain", vertices, triangles);
        Grounding();
    }

    private void Grounding()
    {
        // Native 0x455ad4 builds river00..14 heights; water.pcx IDs >=15 mean no water.
        // The client queries this discrete grid, not the rendered river bank polygon.
        var sector = Ini(ZoneFile("sector.dat"));
        byte[,] water = Pcx.Read(ZoneFile("water.pcx"));
        var levels = new int[15];
        var usedLevels = new bool[15];
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 256; x++)
            if (water[x, y] < 15) usedLevels[water[x, y]] = true;
        for (int i = 0; i < levels.Length; i++)
            // Editor files can retain empty, unused river sections. They cannot
            // affect the exported water grid; referenced heights still validate.
            if (usedLevels[i])
            if (sector.TryGetValue($"river{i:D2}", out var river) && river.TryGetValue("height", out string value))
            {
                levels[i] = int.Parse(value, CultureInfo.InvariantCulture);
                if (levels[i] < 0 || levels[i] > 65535) throw new InvalidDataException("Invalid river height.");
            }
        var heights = new int[256 * 256];
        var waters = new int[256 * 256];
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 256; x++)
        {
            heights[y * 256 + x] = _height[x, y];
            waters[y * 256 + x] = water[x, y] < 15 ? levels[water[x, y]] : 0;
        }
        File.WriteAllText(Path.Combine(_output, $"grounding-{_zoneId:D3}.json"), JsonSerializer.Serialize(new
        {
            Version = 1, OriginX = (int)_offsetX, OriginY = (int)_offsetY,
            Heights = heights, WaterHeights = waters,
            Policy = "Native terrain anti-diagonal floor and water.pcx cell height; NPC upward lift only."
        }));
    }

    private void Fixtures()
    {
        var names = new Dictionary<int, string>();
        foreach (string line in File.ReadLines(ZoneFile("nifs.csv")).Skip(2))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string[] fields = line.Split(',');
            names.Add(int.Parse(fields[0]), fields[2].Trim());
        }
        foreach (string line in File.ReadLines(ZoneFile("fixtures.csv")).Skip(2))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string[] f = line.Split(',');
            try
            {
                int id = int.Parse(f[0]), nifId = int.Parse(f[1]);
                if (f[12] != "0") throw new NotSupportedException($"Fixture {id} flip flag is unsupported.");
                if (!_nifs.TryGetValue(nifId, out NiFile nif))
                {
                    string name = names[nifId];
                    var candidates = new List<string>();
                    foreach (string addon in _addons)
                    foreach (string folder in new[] { "zones/nifs", "nifs", "zones/trees" })
                    {
                        candidates.Add(Path.Combine(addon, folder, name));
                        candidates.Add(Path.Combine(addon, folder, Path.ChangeExtension(name, ".npk"), name));
                    }
                    string path = _assets.Find(candidates.ToArray()) ?? throw new FileNotFoundException($"Fixture {id}: missing NIF {name}.");
                    using var reader = new BinaryReader(File.OpenRead(path));
                    nif = new NiFile(reader, name);
                    if (!nif.Loaded) throw new InvalidDataException($"NIF {name} did not load completely.");
                    _nifs.Add(nifId, nif);
                }
                float scale = Float(f[7]);
                scale = scale == 0 ? 1 : scale / 100;
                Matrix4 placement = Matrix4.CreateScale(scale, -scale, scale);
                if (f.Length >= 19)
                    placement *= Matrix4.CreateFromAxisAngle(new Vector3(Float(f[16]), Float(f[17]), -Float(f[18])), Float(f[15]));
                else placement *= Matrix4.CreateRotationZ(Float(f[6]) / 180 * MathF.PI);
                float x = Float(f[3]), y = Float(f[4]);
                float z = f[11] == "1" ? GroundHeight(x, y) : Float(f[5]);
                placement *= Matrix4.CreateTranslation(x + _offsetX, y + _offsetY, z);
                int doorFixtureId = int.Parse(f[14]);
                ExportNif(nif, placement, doorFixtureId == 0 ? id : doorFixtureId, f[8] != "0");
            }
            catch (Exception ex) { _errors.Add($"Fixture {f[0]}: {ex.Message}"); }
        }
    }

    private float GroundHeight(float x, float y)
    {
        if (x < 0 || y < 0 || x > 65536 || y > 65536) throw new InvalidDataException("Ground-snapped fixture lies outside zone.");
        float gx = x / 256, gy = y / 256;
        int ix = Math.Min((int)gx, 255), iy = Math.Min((int)gy, 255);
        float fx = gx - ix, fy = gy - iy;
        float a = _height[ix, iy], b = _height[Math.Min(ix + 1, 255), iy];
        float c = _height[ix, Math.Min(iy + 1, 255)], d = _height[Math.Min(ix + 1, 255), Math.Min(iy + 1, 255)];
        return fx + fy <= 1 ? a + (b - a) * fx + (c - a) * fy : d + (c - d) * (1 - fx) + (b - d) * (1 - fy);
    }

    private void ExportNif(NiFile nif, Matrix4 placement, int fixtureId, bool staticEnabled)
    {
        bool hasCollision = false, hasVisible = false;
        foreach (NiObject item in nif.ObjectsByRef.Values)
        {
            if (item is not NiTriBasedGeometry candidate) continue;
            bool hasTriangles = candidate.Data.Object switch
            {
                NiTriShapeData shape => shape.Triangles.Length > 0,
                NiTriStripsData strips => strips.Points.Any(strip => strip.Length >= 3),
                _ => false
            };
            if (!hasTriangles) continue;
            bool candidateCollision = false, candidateVisible = false, ignored = false;
            var visited = new HashSet<NiAVObject>();
            for (NiAVObject node = candidate; node != null; node = node.Parent)
            {
                if (!visited.Add(node)) throw new InvalidDataException("Cyclic NIF hierarchy.");
                string name = node.Name.Value ?? "";
                ignored |= name.Contains("nopick", StringComparison.OrdinalIgnoreCase) || name.StartsWith("bounding", StringComparison.OrdinalIgnoreCase);
                candidateCollision |= IsCollisionBranch(name);
                candidateVisible |= name.StartsWith("visible", StringComparison.OrdinalIgnoreCase);
            }
            if (!ignored) { hasCollision |= candidateCollision; hasVisible |= candidateVisible; }
        }
        foreach (NiObject item in nif.ObjectsByRef.Values)
        {
            if (item is not NiTriBasedGeometry geometry) continue;
            if (geometry.Data.Object is not NiGeometryData data) throw new InvalidDataException("Missing geometry data.");
            Matrix4 transform = Matrix4.Identity;
            bool collision = false, visible = false, ignored = false;
            int doorNumber = -1;
            var ancestors = new HashSet<NiAVObject>();
            for (NiAVObject node = geometry; node != null; node = node.Parent)
            {
                if (!ancestors.Add(node)) throw new InvalidDataException("Cyclic NIF hierarchy.");
                string name = node.Name.Value ?? "";
                if (name.Contains("nopick", StringComparison.OrdinalIgnoreCase) || name.StartsWith("bounding", StringComparison.OrdinalIgnoreCase)) ignored = true;
                if (name.Contains("damaged", StringComparison.OrdinalIgnoreCase)) throw new NotSupportedException($"State-dependent NIF node {name} requires keep state binding.");
                if (IsCollisionBranch(name)) collision = true;
                if (name.StartsWith("visible", StringComparison.OrdinalIgnoreCase)) visible = true;
                Match door = Regex.Match(name, "^door([0-9]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (door.Success) doorNumber = int.Parse(door.Groups[1].Value);
                transform *= node.Rotation;
                transform *= Matrix4.CreateScale(node.Scale);
                transform *= Matrix4.CreateTranslation(node.Translation);
            }
            bool staticSelected = staticEnabled && (hasCollision ? collision : hasVisible ? visible : true);
            if (ignored || (!staticSelected && doorNumber < 0)) continue;
            transform *= placement;
            Vector3[] vertices = new Vector3[data.Vertices.Length];
            for (int i = 0; i < vertices.Length; i++) vertices[i] = Vector3.TransformPosition(data.Vertices[i], transform);
            var triangles = new List<(int, int, int)>();
            if (data is NiTriShapeData shape)
            {
                foreach (Triangle t in shape.Triangles) triangles.Add((t.X, t.Y, t.Z));
            }
            else if (data is NiTriStripsData strips)
            {
                foreach (ushort[] strip in strips.Points)
                    for (int i = 2; i < strip.Length; i++)
                        if (strip[i - 2] != strip[i - 1] && strip[i - 1] != strip[i] && strip[i] != strip[i - 2])
                            triangles.Add((i & 1) == 0
                                ? (strip[i - 2], strip[i - 1], strip[i])
                                : (strip[i - 1], strip[i - 2], strip[i]));
            }
            else throw new NotSupportedException($"Unsupported triangle data {data.GetType().Name}.");
            ObjWriter writer = _static;
            if (doorNumber >= 0)
            {
                int doorId = checked(_zoneId * 1000000 + fixtureId * 100 + doorNumber);
                if (!_doors.TryGetValue(doorId, out writer))
                {
                    writer = new ObjWriter(Path.Combine(_output, $"door-{doorId}.candidate.obj"));
                    _doors.Add(doorId, writer);
                }
            }
            writer.Write($"fixture-{fixtureId}", vertices, triangles);
        }
    }

    private bool IsCollisionBranch(string name)
    {
        // Outdoor fixture loader 0x482ba7 disables collisionswitch children, then enables
        // the dedicated collidee branch. The routing container does not make its visible
        // descendants collidable. Interior loaders have separate activation rules and
        // retain their existing policy until independently validated.
        return name.StartsWith("collide", StringComparison.OrdinalIgnoreCase) ||
            (name.StartsWith("collision", StringComparison.OrdinalIgnoreCase) &&
             (_zoneType != 0 || !name.StartsWith("collisionswitch", StringComparison.OrdinalIgnoreCase))) ||
            name.Contains("blockpick", StringComparison.OrdinalIgnoreCase);
    }

    private static float Float(string value) => float.Parse(value, CultureInfo.InvariantCulture);
    private static Dictionary<string, Dictionary<string, string>> Ini(string path)
    {
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> section = null;
        foreach (string raw in File.ReadLines(path))
        {
            string line = raw.Trim();
            if (line.StartsWith(';') || line.StartsWith('#') || line.Length == 0) continue;
            if (line.StartsWith('[') && line.EndsWith(']')) result[line[1..^1]] = section = new(StringComparer.OrdinalIgnoreCase);
            else if (section != null && line.IndexOf('=') is int split && split >= 0) section[line[..split].Trim()] = line[(split + 1)..].Trim();
        }
        return result;
    }
}

internal sealed class ObjWriter : IDisposable
{
    private readonly StreamWriter _writer;
    private int _vertexCount;
    public int Triangles { get; private set; }
    public ObjWriter(string path) => _writer = new StreamWriter(path);
    public void Write(string name, Vector3[] vertices, List<(int A, int B, int C)> triangles)
    {
        _writer.WriteLine($"g {name}");
        foreach (Vector3 v in vertices)
        {
            if (!float.IsFinite(v.X) || !float.IsFinite(v.Y) || !float.IsFinite(v.Z)) throw new InvalidDataException("Nonfinite transformed vertex.");
            _writer.WriteLine(FormattableString.Invariant($"v {v.X / 32:R} {v.Z / 32:R} {v.Y / 32:R}"));
        }
        foreach (var t in triangles)
        {
            if (t.A < 0 || t.B < 0 || t.C < 0 || t.A >= vertices.Length || t.B >= vertices.Length || t.C >= vertices.Length) throw new InvalidDataException("Invalid NIF triangle index.");
            _writer.WriteLine($"f {_vertexCount + t.A + 1} {_vertexCount + t.B + 1} {_vertexCount + t.C + 1}");
            Triangles++;
        }
        _vertexCount += vertices.Length;
    }
    public void Dispose() => _writer.Dispose();
}

internal static class Pcx
{
    public static byte[,] Read(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        byte[] header = reader.ReadBytes(128);
        if (header.Length != 128 || header[0] != 10 || header[2] != 1 || header[3] != 8 || header[65] != 1) throw new InvalidDataException("Unsupported PCX encoding.");
        int width = BitConverter.ToUInt16(header, 8) - BitConverter.ToUInt16(header, 4) + 1;
        int height = BitConverter.ToUInt16(header, 10) - BitConverter.ToUInt16(header, 6) + 1;
        int stride = BitConverter.ToUInt16(header, 66);
        if (width != 256 || height != 256 || stride < width) throw new InvalidDataException("Expected 256x256 terrain PCX.");
        byte[,] pixels = new byte[width, height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < stride;)
        {
            byte value = reader.ReadByte();
            int count = 1;
            if ((value & 0xc0) == 0xc0) { count = value & 0x3f; value = reader.ReadByte(); }
            if (count == 0 || x + count > stride) throw new InvalidDataException("Invalid PCX run.");
            for (int i = 0; i < count; i++, x++) if (x < width) pixels[x, y] = value;
        }
        return pixels;
    }
}
