using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using OpenDAoC.Pathing;

namespace DOL.GS
{
    /// <summary>The client's bound.csv walls are independent of terrain and rectangular zone extents.</summary>
    internal static partial class ClientZoneBoundaries
    {
        internal readonly record struct Segment(Vector2 Start, Vector2 End);
        private static readonly ConcurrentDictionary<(string Family, ushort Skin), Segment[]> LocalSegments = new();
        private static readonly Lazy<Dictionary<ushort, string>> RegionFamilies = new(() => ReadMap("regions.csv"));
        private static readonly Lazy<Dictionary<ushort, string>> ZoneProxies = new(() => ReadMap("proxies.csv"));
        private static readonly EDtPolyFlags[] AllPolygons = [EDtPolyFlags.All, 0];
        private const float Clearance = 32;

        internal static Segment[] Read(TextReader reader, Vector2 offset)
        {
            List<Segment> segments = new();
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line) || line.Trim().Equals("Bounds", StringComparison.OrdinalIgnoreCase)
                    || line.TrimStart().StartsWith("ID,", StringComparison.OrdinalIgnoreCase))
                    continue;
                string[] fields = line.Split(',');
                if (fields.Length < 2 || !int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int closed)
                    || !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count)
                    || count < 1 || count > 98 || fields.Length < 2 + count * 2)
                    throw new InvalidDataException("Invalid client zone boundary row.");
                for (int i = 2 + count * 2; i < fields.Length; i++)
                    if (!string.IsNullOrWhiteSpace(fields[i]))
                        throw new InvalidDataException("Unexpected client zone boundary coordinates.");
                Vector2 first = Point(0), previous = first;
                for (int i = 1; i < count; i++)
                {
                    Vector2 next = Point(i);
                    if (previous != next)
                        segments.Add(new Segment(previous, next));
                    previous = next;
                }
                // Verified client parser: nonzero closes the line; zero leaves its exits open.
                if (closed != 0 && previous != first)
                    segments.Add(new Segment(previous, first));
                Vector2 Point(int index)
                {
                    Vector2 point = new(float.Parse(fields[2 + index * 2], CultureInfo.InvariantCulture),
                        float.Parse(fields[3 + index * 2], CultureInfo.InvariantCulture));
                    if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
                        throw new InvalidDataException("Non-finite client boundary point.");
                    return offset + point;
                }
            }
            return segments.ToArray();
        }

        internal static int Apply(DetourNavMesh mesh, Zone zone)
        {
            Segment[] segments = LocalSegments.GetOrAdd(AssetKey(zone), static key =>
            {
                string file = AssetFile(key.Family, key.Skin);
                if (!File.Exists(file))
                    return Array.Empty<Segment>();
                using StreamReader reader = File.OpenText(file);
                return Read(reader, Vector2.Zero);
            });
            if (segments.Length == 0)
                return 0;
            using DetourNavMeshQuery query = mesh.CreateQuery();
            HashSet<ulong> blocked = new();
            ulong[] candidates = new ulong[256];
            Span<Vector3> vertices = stackalloc Vector3[12];
            Vector2 offset = new(zone.XOffset, zone.YOffset);
            foreach (Segment local in segments)
            {
                Segment segment = new(local.Start + offset, local.End + offset);
                // Small boxes avoid blocking the enormous bounding box around a diagonal wall.
                int pieces = Math.Max(1, (int)Math.Ceiling(Vector2.Distance(segment.Start, segment.End) / 512));
                for (int part = 0; part < pieces; part++)
                {
                    Vector2 a = Vector2.Lerp(segment.Start, segment.End, (float)part / pieces);
                    Vector2 b = Vector2.Lerp(segment.Start, segment.End, (float)(part + 1) / pieces);
                    Vector2 center = (a + b) * 0.5f;
                    Vector3 extents = new(Math.Abs(b.X - a.X) * 0.5f + Clearance, Math.Abs(b.Y - a.Y) * 0.5f + Clearance, 131072);
                    int count;
                    while ((count = query.GetPolysInBox(new Vector3(center, 0), extents, AllPolygons, candidates)) >= candidates.Length)
                    {
                        if (candidates.Length >= 16384)
                            throw new InvalidDataException("Client boundary polygon query exceeded its safe capacity.");
                        candidates = new ulong[candidates.Length * 2];
                    }
                    for (int i = 0; i < count; i++)
                    {
                        ulong poly = candidates[i];
                        if (!blocked.Contains(poly) && query.TryGetPolyVertices(poly, vertices, out int vertexCount, out _)
                            && TouchesPolygon(segment, vertices[..vertexCount], Clearance))
                            blocked.Add(poly);
                    }
                }
            }
            ulong[] refs = new ulong[blocked.Count];
            blocked.CopyTo(refs);
            if (!mesh.UpdateFlags(refs, 0, EDtPolyFlags.BlockingZoneBoundary).Succeeded())
                throw new InvalidDataException("Could not apply client zone boundary collision flags.");
            return refs.Length;
        }

        private static (string Family, ushort Skin) AssetKey(Zone zone)
        {
            string family = RegionFamilies.Value.GetValueOrDefault(zone.ZoneRegion.Skin, "classic");
            ushort skin = ZoneProxies.Value.TryGetValue(zone.ZoneSkinID, out string proxy)
                ? ushort.Parse(proxy, CultureInfo.InvariantCulture) : zone.ZoneSkinID;
            return (family, skin);
        }

        internal static bool BlocksSegment(Zone zone, Vector3 start, Vector3 end)
        {
            // Mesh initialization already loaded these walls. Never perform file I/O while moving.
            if (!LocalSegments.TryGetValue(AssetKey(zone), out Segment[] segments))
                return false;
            Vector2 a = new(start.X - zone.XOffset, start.Y - zone.YOffset);
            Vector2 b = new(end.X - zone.XOffset, end.Y - zone.YOffset);
            foreach (Segment wall in segments)
                if (Intersects(a, b, wall.Start, wall.End))
                    return true;
            return false;
        }

        internal static Segment[] CachedSegments(Zone zone)
            => LocalSegments.TryGetValue(AssetKey(zone), out Segment[] segments) ? segments : Array.Empty<Segment>();

        internal static bool HasSegmentClearance(ReadOnlySpan<Segment> segments, Vector2 offset, Vector3 start, Vector3 end, float clearance)
        {
            Vector2 a = new(start.X - offset.X, start.Y - offset.Y), b = new(end.X - offset.X, end.Y - offset.Y);
            float squared = clearance * clearance;
            foreach (Segment wall in segments)
                if (Intersects(a, b, wall.Start, wall.End)
                    || DistanceSquared(a, wall.Start, wall.End) < squared || DistanceSquared(b, wall.Start, wall.End) < squared
                    || DistanceSquared(wall.Start, a, b) < squared || DistanceSquared(wall.End, a, b) < squared)
                    return false;
            return true;
        }

        internal static string AssetFile(string family, ushort skin)
        {
            if (family is not ("classic" or "frontiers" or "phousing" or "tutorial"))
                throw new InvalidDataException("Unknown client boundary asset family.");
            return family == "classic" ? Path.Combine("zone-boundaries", $"zone{skin:D3}.csv")
                : Path.Combine("zone-boundaries", family, $"zone{skin:D3}.csv");
        }

        private static Dictionary<ushort, string> ReadMap(string name)
        {
            Dictionary<ushort, string> map = new();
            string path = Path.Combine("zone-boundaries", name);
            if (!File.Exists(path))
                return map;
            using StreamReader reader = File.OpenText(path);
            reader.ReadLine(); // Recorded registry column names.
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                string[] fields = line.Split(',');
                if (fields.Length == 2)
                    map.Add(ushort.Parse(fields[0], CultureInfo.InvariantCulture), fields[1].Trim());
            }
            return map;
        }

        internal static bool TouchesPolygon(Segment wall, ReadOnlySpan<Vector3> vertices, float clearance)
        {
            if (vertices.Length < 2)
                return false;
            bool startPositive = false, startNegative = false, endPositive = false, endNegative = false;
            float marginSquared = clearance * clearance;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector2 a = new(vertices[i].X, vertices[i].Y);
                Vector3 vertex = vertices[(i + 1) % vertices.Length];
                Vector2 b = new(vertex.X, vertex.Y);
                double startSide = Cross(b - a, wall.Start - a), endSide = Cross(b - a, wall.End - a);
                startPositive |= startSide > 0; startNegative |= startSide < 0;
                endPositive |= endSide > 0; endNegative |= endSide < 0;
                if (Intersects(wall.Start, wall.End, a, b)
                    || DistanceSquared(a, wall.Start, wall.End) <= marginSquared
                    || DistanceSquared(b, wall.Start, wall.End) <= marginSquared
                    || DistanceSquared(wall.Start, a, b) <= marginSquared
                    || DistanceSquared(wall.End, a, b) <= marginSquared)
                    return true;
            }
            return vertices.Length >= 3 && (!(startPositive && startNegative) || !(endPositive && endNegative));
        }

        private static double Cross(Vector2 a, Vector2 b) => (double)a.X * b.Y - (double)a.Y * b.X;

        private static bool Intersects(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            double abC = Cross(b - a, c - a), abD = Cross(b - a, d - a);
            double cdA = Cross(d - c, a - c), cdB = Cross(d - c, b - c);
            return Math.Max(Math.Min(a.X, b.X), Math.Min(c.X, d.X)) <= Math.Min(Math.Max(a.X, b.X), Math.Max(c.X, d.X))
                && Math.Max(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)) <= Math.Min(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y))
                && ((abC <= 0 && abD >= 0) || (abD <= 0 && abC >= 0))
                && ((cdA <= 0 && cdB >= 0) || (cdB <= 0 && cdA >= 0));
        }

        private static float DistanceSquared(Vector2 point, Vector2 a, Vector2 b)
        {
            Vector2 delta = b - a;
            float fraction = delta.LengthSquared() > 0 ? Math.Clamp(Vector2.Dot(point - a, delta) / delta.LengthSquared(), 0, 1) : 0;
            return Vector2.DistanceSquared(point, a + fraction * delta);
        }
    }
}
