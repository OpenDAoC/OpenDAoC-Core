using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Globalization;
using System.Text.Json;

namespace DOL.GS;

/// <summary>Immutable, offline-exported keep component collision templates.</summary>
internal sealed class ServerLosKeepCatalog
{
    internal static readonly ServerLosKeepCatalog Empty = new(new());
    private readonly Dictionary<int, Template> _templates;
    private ServerLosKeepCatalog(Dictionary<int, Template> templates) => _templates = templates;
    internal int SupportedTemplateCount { get; private init; }
    internal bool TryGet(int skin, int height, out Template template)
    {
        template = null;
        return (uint)skin <= 255 && (uint)height <= 255 && _templates.TryGetValue((skin << 8) | height, out template);
    }

    internal static ServerLosKeepCatalog LoadDirectory(string directory)
    {
        string path = Path.Combine(directory, "keep-catalog.json");
        if (!File.Exists(path)) return Empty;
        Data data = JsonSerializer.Deserialize<Data>(File.ReadAllText(path));
        if (data == null || data.Version != 1 || data.Coordinates != "keep-local-xyz-swizzle-1/32" || data.Templates == null || data.Templates.Length > 65536)
            throw new InvalidDataException("Unsupported keep LoS catalog.");
        Dictionary<int, Template> templates = new();
        Dictionary<string, MeshAsset> meshes = new(StringComparer.OrdinalIgnoreCase);
        MeshAsset Mesh(string file, bool empty)
        {
            if (file == null && empty) return null;
            if (empty || string.IsNullOrWhiteSpace(file) || file != Path.GetFileName(file) || file.Contains('/') || file.Contains('\\') || !file.EndsWith(".obj", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Keep collision mesh must be a local .obj filename, or explicitly empty.");
            if (!meshes.TryGetValue(file, out var mesh))
            {
                string text = File.ReadAllText(Path.Combine(directory, file));
                Bounds bounds = Bounds.Empty;
                using var vertices = new StringReader(text);
                for (string line; (line = vertices.ReadLine()) != null;)
                {
                    string[] fields = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    if (fields.Length >= 4 && fields[0] == "v")
                        bounds = bounds.Include(new Vector3(float.Parse(fields[1], CultureInfo.InvariantCulture), float.Parse(fields[2], CultureInfo.InvariantCulture), float.Parse(fields[3], CultureInfo.InvariantCulture)));
                }
                using var reader = new StringReader(text);
                mesh = new(LosCollisionMesh.Load(reader), bounds);
                meshes.Add(file, mesh);
            }
            return mesh;
        }
        foreach (TemplateData row in data.Templates)
        {
            if (row == null || (uint)row.Skin > 255 || (uint)row.Height > 255)
                throw new InvalidDataException("Invalid keep template key.");
            int key = (row.Skin << 8) | row.Height;
            Template template;
            if (!row.Supported) template = new(false, null, null, false, null, Array.Empty<Door>(), Bounds.Empty);
            else
            {
                DoorData[] sourceDoors = row.Doors ?? Array.Empty<DoorData>();
                if (sourceDoors.Length > 9) throw new InvalidDataException("Too many keep doors.");
                Door[] doors = new Door[sourceDoors.Length];
                int seen = 0;
                for (int i = 0; i < doors.Length; i++)
                {
                    DoorData d = sourceDoors[i];
                    if (d == null || d.Number < 1 || d.Number > 9 || (seen & (1 << d.Number)) != 0)
                        throw new InvalidDataException("Invalid or duplicate keep door number.");
                    seen |= 1 << d.Number;
                    MeshAsset closed = Mesh(d.ClosedMesh, false), open = d.OpenSupported ? Mesh(d.OpenMesh, false) : null;
                    Bounds swept = d.SweptBounds == null ? throw new InvalidDataException("Door animation requires conservative swept bounds.") : Bounds.FromArray(d.SweptBounds);
                    if (!swept.IsEmpty && (!swept.Contains(closed.Bounds) || (open != null && !swept.Contains(open.Bounds))))
                        throw new InvalidDataException("Door swept bounds must contain both endpoint meshes.");
                    doors[i] = new(d.Number, closed, d.OpenSupported, open, swept, d.IntactPresent, d.DestroyedPresent);
                }
                MeshAsset intact = Mesh(row.IntactMesh, row.IntactEmpty), destroyed = Mesh(row.DestroyedMesh, row.DestroyedEmpty);
                MeshAsset climb = row.ClimbMesh == null ? null : Mesh(row.ClimbMesh, false);
                Bounds bounds = Bounds.Empty.Include(intact?.Bounds ?? Bounds.Empty).Include(destroyed?.Bounds ?? Bounds.Empty).Include(climb?.Bounds ?? Bounds.Empty);
                foreach (Door door in doors) bounds = bounds.Include(door.Closed.Bounds).Include(door.Open?.Bounds ?? Bounds.Empty).Include(door.Swept);
                template = new(true, intact, destroyed, row.ClimbSupported, climb, doors, bounds);
            }
            if (!templates.TryAdd(key, template)) throw new InvalidDataException("Duplicate keep template key.");
        }
        int supported = 0;
        Bounds extent = Bounds.Empty;
        foreach (Template template in templates.Values)
            if (template.Supported) { supported++; extent = extent.Include(template.Bounds); }
        return new(templates) { SupportedTemplateCount = supported, Extent = extent };
    }

    /// <summary>Union of every supported template's local bounds, whatever skin or height a component later reports.</summary>
    internal Bounds Extent { get; private init; } = Bounds.Empty;

    internal sealed record Template(bool Supported, MeshAsset Intact, MeshAsset Destroyed,
        bool ClimbSupported, MeshAsset Climb, Door[] Doors, Bounds Bounds);
    internal sealed record Door(int Number, MeshAsset Closed, bool OpenSupported, MeshAsset Open, Bounds Swept, bool IntactPresent, bool DestroyedPresent);
    internal sealed record MeshAsset(LosCollisionMesh Mesh, Bounds Bounds)
    {
        internal bool Intersects(Vector3 source, Vector3 target) => Bounds.Intersects(source, target) && Mesh.Intersects(source, target);
    }
    internal readonly record struct Bounds(Vector3 Min, Vector3 Max)
    {
        internal static Bounds Empty => new(new(float.PositiveInfinity), new(float.NegativeInfinity));
        internal bool IsEmpty => Min.X > Max.X;
        internal Bounds Include(Vector3 point) => new(Vector3.Min(Min, point), Vector3.Max(Max, point));
        internal Bounds Include(Bounds other) => other.IsEmpty ? this : new(Vector3.Min(Min, other.Min), Vector3.Max(Max, other.Max));
        internal bool Contains(Bounds other) => other.IsEmpty || Min.X <= other.Min.X && Min.Y <= other.Min.Y && Min.Z <= other.Min.Z && Max.X >= other.Max.X && Max.Y >= other.Max.Y && Max.Z >= other.Max.Z;
        internal static Bounds FromArray(float[] values)
        {
            if (values.Length != 6) throw new InvalidDataException("Invalid keep collision bounds.");
            foreach (float v in values) if (!float.IsFinite(v)) throw new InvalidDataException("Nonfinite keep collision bounds.");
            Bounds box = new(new(values[0], values[1], values[2]), new(values[3], values[4], values[5]));
            if (box.Min.X > box.Max.X || box.Min.Y > box.Max.Y || box.Min.Z > box.Max.Z) throw new InvalidDataException("Inverted keep collision bounds.");
            return box;
        }
        internal bool Intersects(Vector3 source, Vector3 target)
        {
            if (IsEmpty) return false;
            float enter = 0, exit = 1;
            Vector3 delta = target - source;
            return Axis(source.X, delta.X, Min.X, Max.X, ref enter, ref exit) && Axis(source.Y, delta.Y, Min.Y, Max.Y, ref enter, ref exit) && Axis(source.Z, delta.Z, Min.Z, Max.Z, ref enter, ref exit);
        }
        private static bool Axis(float p, float d, float min, float max, ref float enter, ref float exit)
        {
            if (d == 0) return p >= min && p <= max;
            float a = (min - p) / d, b = (max - p) / d;
            if (a > b) (a, b) = (b, a);
            enter = MathF.Max(enter, a); exit = MathF.Min(exit, b);
            return enter <= exit;
        }
    }
    public sealed class Data
    {
        public int Version { get; set; }
        public string Coordinates { get; set; }
        public TemplateData[] Templates { get; set; }
    }
    public sealed class TemplateData
    {
        public int Skin { get; set; }
        public int Height { get; set; }
        public bool Supported { get; set; }
        public string IntactMesh { get; set; }
        public bool IntactEmpty { get; set; }
        public string DestroyedMesh { get; set; }
        public bool DestroyedEmpty { get; set; }
        public string ClimbMesh { get; set; }
        public bool ClimbSupported { get; set; }
        public DoorData[] Doors { get; set; }
    }
    public sealed class DoorData
    {
        public int Number { get; set; }
        public string ClosedMesh { get; set; }
        public string OpenMesh { get; set; }
        public bool OpenSupported { get; set; }
        public float[] SweptBounds { get; set; }
        public bool IntactPresent { get; set; } = true;
        public bool DestroyedPresent { get; set; } = true;
    }
}
