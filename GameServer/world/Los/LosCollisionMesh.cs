using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Text;
using System.Threading;

namespace DOL.GS
{
    /// <summary>
    /// Immutable, two-sided triangle collision in the input mesh's coordinate system.
    /// Build/load on startup, never on a gameplay query. OBJ faces must be triangles or convex polygons.
    /// </summary>
    internal sealed partial class LosCollisionMesh
    {
        private readonly Triangle[] _triangles;
        private readonly Bounds[] _triangleBounds;
        private readonly QueryTriangle[] _queryTriangles;
        private readonly TerrainGrid _terrain;
        private readonly Node[] _nodes;
        private readonly WideNode[] _wideNodes;
        private static long _nextIdentity;
        private readonly long _identity = Interlocked.Increment(ref _nextIdentity);
        // Cache only immutable mesh results. Entries retain IDs, not mesh objects,
        // so reloaded snapshots can be collected. No shared mutable query state.
        [ThreadStatic] private static RayCache _rayCache;
        private const int RayCacheSize = 4096;
        private sealed class RayCache
        {
            public readonly RayCacheEntry[] Entries = new RayCacheEntry[RayCacheSize];
            public int Samples, Hits, Bypass;
        }
        private struct RayCacheEntry
        {
            public long Mesh;
            public Vector3 Start, End;
            public bool Blocked;
        }

        private LosCollisionMesh(Triangle[] triangles, TerrainGrid terrain = null)
        {
            if (triangles.Length == 0 && terrain == null)
                throw new InvalidDataException("An LoS mesh must contain collision triangles.");
            _terrain = terrain;
            if (triangles.Length == 0)
            {
                _nodes = Array.Empty<Node>();
                _queryTriangles = Array.Empty<QueryTriangle>();
                return;
            }

            _triangles = triangles;
            // Only fixture triangles need hierarchy bounds. Terrain stays in its
            // grid, and this temporary array is released with the build vertices.
            _triangleBounds = new Bounds[triangles.Length];
            for (int i = 0; i < triangles.Length; i++)
            {
                Bounds bounds = Bounds.Empty;
                bounds.Include(triangles[i].A);
                bounds.Include(triangles[i].B);
                bounds.Include(triangles[i].C);
                _triangleBounds[i] = bounds;
            }
            var nodes = new List<Node>();
            Build(nodes, 0, triangles.Length, 0);
            _nodes = nodes.ToArray();
            if (Vector256.IsHardwareAccelerated && _nodes[0].Count == 0)
                _wideNodes = BuildWideNodes();
            // Build-only centers and original vertices are no longer needed.
            // Compact query triangles cache the exact same float edge subtraction.
            _queryTriangles = new QueryTriangle[triangles.Length];
            for (int i = 0; i < triangles.Length; i++) _queryTriangles[i] = new QueryTriangle(triangles[i]);
            _triangles = null;
            _triangleBounds = null;
        }

        public int TriangleCount => _queryTriangles.Length + (_terrain?.TriangleCount ?? 0);
        internal bool UsesTerrainGrid => _terrain != null;

        public static LosCollisionMesh Load(string path)
        {
            // Large exported zones otherwise issue a read for every few KB.
            // Keep both reader buffers below the large-object-heap threshold;
            // small door meshes retain the small default buffer size.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 1, options: FileOptions.SequentialScan);
            return LoadWithCache(path, stream);
        }

        private static LosCollisionMesh ReadSource(FileStream stream)
        {
            int bufferSize = (int)Math.Clamp(stream.Length, 1024, 32 * 1024);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: bufferSize);
            return Load(reader);
        }

        internal static LosCollisionMesh Load(TextReader reader)
        {
            ArgumentNullException.ThrowIfNull(reader);
            var vertices = new List<Vector3>();
            var triangles = new List<Triangle>();
            var terrainTriangles = new List<Triangle>();
            bool terrainGroup = false;
            string raw;
            int lineNumber = 0;
            while ((raw = reader.ReadLine()) != null)
            {
                lineNumber++;
                ReadOnlySpan<char> line = raw.AsSpan();
                int comment = line.IndexOf('#');
                if (comment >= 0)
                    line = line[..comment];
                ReadOnlySpan<char> kind = NextField(ref line);
                if (kind.IsEmpty)
                    continue;

                try
                {
                    if (kind.SequenceEqual("g"))
                        terrainGroup = NextField(ref line).SequenceEqual("terrain") && NextField(ref line).IsEmpty;
                    else if (kind.SequenceEqual("v"))
                    {
                        ReadOnlySpan<char> x = NextField(ref line), y = NextField(ref line), z = NextField(ref line);
                        if (x.IsEmpty || y.IsEmpty || z.IsEmpty || !NextField(ref line).IsEmpty)
                            throw new InvalidDataException("Expected three vertex coordinates.");
                        var vertex = new Vector3(ParseFloat(x), ParseFloat(y), ParseFloat(z));
                        vertices.Add(vertex);
                    }
                    else if (kind.SequenceEqual("f"))
                    {
                        ReadOnlySpan<char> a = NextField(ref line), b = NextField(ref line), c = NextField(ref line);
                        if (a.IsEmpty || b.IsEmpty || c.IsEmpty)
                            throw new InvalidDataException("Expected at least three face indices.");
                        int first = ParseIndex(a, vertices.Count);
                        int previous = ParseIndex(b, vertices.Count);
                        do
                        {
                            int next = ParseIndex(c, vertices.Count);
                            (terrainGroup ? terrainTriangles : triangles).Add(new Triangle(vertices[first], vertices[previous], vertices[next]));
                            previous = next;
                        }
                        while (!(c = NextField(ref line)).IsEmpty);
                    }
                    // Other OBJ metadata does not change static collision geometry.
                }
                catch (Exception ex) when (ex is FormatException or OverflowException or InvalidDataException)
                {
                    throw new InvalidDataException($"Invalid LoS OBJ at line {lineNumber}: {ex.Message}", ex);
                }
            }

            TerrainGrid terrain = TerrainGrid.TryCreate(terrainTriangles);
            if (terrain == null) triangles.AddRange(terrainTriangles);
            return new LosCollisionMesh(triangles.ToArray(), terrain);
        }

        private static ReadOnlySpan<char> NextField(ref ReadOnlySpan<char> line)
        {
            line = line.TrimStart();
            int length = 0;
            while (length < line.Length && !char.IsWhiteSpace(line[length])) length++;
            ReadOnlySpan<char> field = line[..length];
            line = line[length..];
            return field;
        }

        private static float ParseFloat(ReadOnlySpan<char> token)
        {
            float value = float.Parse(token, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (!float.IsFinite(value))
                throw new InvalidDataException("Vertex coordinates must be finite.");
            return value;
        }

        private static int ParseIndex(ReadOnlySpan<char> token, int vertexCount)
        {
            int slash = token.IndexOf('/');
            ReadOnlySpan<char> indexToken = slash < 0 ? token : token[..slash];
            int index = int.Parse(indexToken, NumberStyles.Integer, CultureInfo.InvariantCulture);
            long resolved = index > 0 ? (long)index - 1 : (long)vertexCount + index;
            if (index == 0 || resolved < 0 || resolved >= vertexCount)
                throw new InvalidDataException("Face references an unavailable vertex.");
            return (int)resolved;
        }

        /// <summary>Tests the open segment; contact at either endpoint alone is not an obstruction.</summary>
        public bool Intersects(Vector3 start, Vector3 end)
        {
            if (!IsFinite(start) || !IsFinite(end))
                throw new ArgumentException("LoS endpoints must be finite.");
            Vector3 direction = end - start;
            if (!IsFinite(direction))
                throw new ArgumentException("LoS segment exceeds the coordinate range.");
            return IntersectsValidated(start, end, direction);
        }

        /// <summary>False exactly when <see cref="IntersectsValidated"/> rejects by the root bounds of a terrain-free mesh.</summary>
        internal bool MayIntersect(Vector3 start, Vector3 end) =>
            _terrain != null || _nodes[0].Bounds.OverlapsSegmentBounds(start, end);

        /// <summary>Provider-only path: endpoints and direction were validated once for the whole query.</summary>
        internal bool IntersectsValidated(Vector3 start, Vector3 end, Vector3 direction)
        {
            if (direction == Vector3.Zero)
                return false;
            // Far-away door/fixture meshes are cheaper to reject than to cache.
            if (_terrain == null && !_nodes[0].Bounds.OverlapsSegmentBounds(start, end)) return false;
            var cache = _rayCache ??= new RayCache();
            int slot = -1;
            // Avoid hashing constantly moving rays when recent reuse is low.
            // Periodically sample again; bypass affects cost, never visibility.
            if (cache.Bypass > 0)
            {
                cache.Bypass--;
            }
            else
            {
                uint hash = (uint)_identity ^ (uint)(_identity >> 32);
                hash ^= (uint)BitConverter.SingleToInt32Bits(start.X) ^
                    BitOperations.RotateLeft((uint)BitConverter.SingleToInt32Bits(start.Y), 5) ^
                    BitOperations.RotateLeft((uint)BitConverter.SingleToInt32Bits(start.Z), 10) ^
                    BitOperations.RotateLeft((uint)BitConverter.SingleToInt32Bits(end.X), 15) ^
                    BitOperations.RotateLeft((uint)BitConverter.SingleToInt32Bits(end.Y), 20) ^
                    BitOperations.RotateLeft((uint)BitConverter.SingleToInt32Bits(end.Z), 25);
                hash ^= hash >> 16; hash *= 0x85ebca6bu;
                hash ^= hash >> 13; hash *= 0xc2b2ae35u;
                hash ^= hash >> 16;
                slot = (int)(hash & (RayCacheSize - 1));
                ref RayCacheEntry entry = ref cache.Entries[slot];
                bool hit = entry.Mesh == _identity && entry.Start == start && entry.End == end;
                if (hit) cache.Hits++;
                if (++cache.Samples == 256)
                {
                    if (cache.Hits < 64) cache.Bypass = 4096;
                    cache.Samples = 0;
                    cache.Hits = 0;
                }
                if (hit)
                    return entry.Blocked;
            }
            bool blocked;
            if (_terrain != null && _terrain.Intersects(start, direction)) blocked = true;
            else if (_nodes.Length == 0) blocked = false;
            // Most door meshes are far from the segment. Reject them with exact
            // endpoint comparisons before computing reciprocals or traversing.
            else if (_terrain != null && !_nodes[0].Bounds.OverlapsSegmentBounds(start, end)) blocked = false;
            else
            {
                var ray = new Ray(start, direction);
                if (_wideNodes != null) blocked = IntersectsWide(start, direction, in ray);
                else
                {
                    // Median splits are capped at 48 levels, so 64 pending nodes suffice.
                    Span<int> stack = stackalloc int[64];
                    int count = 1;
                    blocked = false;
                    stack[0] = 0;
                    while (count != 0 && !blocked)
                    {
                        ref readonly Node node = ref _nodes[stack[--count]];
                        if (!node.Bounds.Intersects(in ray, out _)) continue;
                        if (node.Count > 0)
                        {
                            for (int i = node.Start; i < node.Start + node.Count; i++)
                                if (_queryTriangles[i].Intersects(start, direction))
                                { blocked = true; break; }
                        }
                        else
                        {
                            stack[count++] = node.Left;
                            stack[count++] = node.Right;
                        }
                    }
                }
            }
            if (slot >= 0)
                cache.Entries[slot] = new RayCacheEntry { Mesh = _identity, Start = start, End = end, Blocked = blocked };
            return blocked;
        }

        private bool IntersectsWide(Vector3 start, Vector3 direction, in Ray ray)
        {
            // Packing two binary levels gives at most 24 wide levels and 73
            // pending entries. Negative entries encode already-tested leaves.
            Span<int> stack = stackalloc int[96];
            int count = 1;
            stack[0] = 0;
            while (count > 0)
            {
                int index = stack[--count];
                if (index < 0)
                {
                    ref readonly Node leaf = ref _nodes[~index];
                    for (int i = leaf.Start; i < leaf.Start + leaf.Count; i++)
                        if (_queryTriangles[i].Intersects(start, direction)) return true;
                    continue;
                }
                ref readonly WideNode node = ref _wideNodes[index];
                uint mask = node.Intersections(in ray);
                while (mask != 0)
                {
                    int lane = BitOperations.TrailingZeroCount(mask);
                    stack[count++] = node.Children.GetElement(lane);
                    mask &= mask - 1;
                }
            }
            return false;
        }

        private WideNode[] BuildWideNodes()
        {
            // Wide nodes are large. Count first to avoid list growth and a
            // second full array copy while loading all zones concurrently.
            var packed = new WideNode[CountWideNodes(0)];
            int next = 0;
            Pack(0, packed, ref next);
            return packed;
        }

        private int CountWideNodes(int index)
        {
            if (_nodes[index].Count > 0) return 0;
            int count = 1;
            for (int side = 0; side < 2; side++)
            {
                int child = side == 0 ? _nodes[index].Left : _nodes[index].Right;
                if (_nodes[child].Count == 0)
                    count += CountWideNodes(_nodes[child].Left) + CountWideNodes(_nodes[child].Right);
            }
            return count;
        }

        private int Pack(int index, WideNode[] packed, ref int next)
        {
            if (_nodes[index].Count > 0) return ~index;
            Span<int> children = stackalloc int[4];
            int count = 0;
            for (int side = 0; side < 2; side++)
            {
                int child = side == 0 ? _nodes[index].Left : _nodes[index].Right;
                if (_nodes[child].Count > 0) children[count++] = child;
                else { children[count++] = _nodes[child].Left; children[count++] = _nodes[child].Right; }
            }
            int result = next++;
            Span<Bounds> bounds = stackalloc Bounds[4];
            Span<int> entries = stackalloc int[4];
            for (int i = 0; i < 4; i++)
            {
                bounds[i] = i < count ? _nodes[children[i]].Bounds : Bounds.Empty;
                entries[i] = i < count ? Pack(children[i], packed, ref next) : 0;
            }
            packed[result] = new WideNode(bounds, entries);
            return result;
        }

        private readonly struct WideNode
        {
            // Source bounds are floats. Keep them compact in memory and widen
            // exactly to doubles for intersection arithmetic.
            private readonly Vector128<float> _minX, _maxX, _minY, _maxY, _minZ, _maxZ;
            private readonly uint _validMask;
            public readonly Vector128<int> Children;
            public WideNode(ReadOnlySpan<Bounds> b, ReadOnlySpan<int> entries)
            {
                _minX = Vector128.Create(b[0].Min.X, b[1].Min.X, b[2].Min.X, b[3].Min.X);
                _maxX = Vector128.Create(b[0].Max.X, b[1].Max.X, b[2].Max.X, b[3].Max.X);
                _minY = Vector128.Create(b[0].Min.Y, b[1].Min.Y, b[2].Min.Y, b[3].Min.Y);
                _maxY = Vector128.Create(b[0].Max.Y, b[1].Max.Y, b[2].Max.Y, b[3].Max.Y);
                _minZ = Vector128.Create(b[0].Min.Z, b[1].Min.Z, b[2].Min.Z, b[3].Min.Z);
                _maxZ = Vector128.Create(b[0].Max.Z, b[1].Max.Z, b[2].Max.Z, b[3].Max.Z);
                Children = Vector128.Create(entries[0], entries[1], entries[2], entries[3]);
                _validMask = Vector128.ExtractMostSignificantBits(Vector128.LessThanOrEqual(_minX, _maxX));
            }
            public uint Intersections(in Ray ray)
            {
                var near = Vector256<double>.Zero;
                var far = Vector256.Create(1.0);
                Clip(ray.Origin.X, ray.Direction.X, ray.InvX, _minX, _maxX, ref near, ref far);
                Clip(ray.Origin.Y, ray.Direction.Y, ray.InvY, _minY, _maxY, ref near, ref far);
                Clip(ray.Origin.Z, ray.Direction.Z, ray.InvZ, _minZ, _maxZ, ref near, ref far);
                var padding = Vector256.Create(8.881784197001252e-16);
                near -= Vector256.Abs(near) * padding;
                far += Vector256.Abs(far) * padding;
                return Vector256.ExtractMostSignificantBits(Vector256.GreaterThanOrEqual(far, near)) & _validMask;
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void Clip(float origin, float direction, double inverse, Vector128<float> compactMin, Vector128<float> compactMax, ref Vector256<double> near, ref Vector256<double> far)
            {
                var min = Vector256.WidenLower(compactMin.ToVector256Unsafe());
                var max = Vector256.WidenLower(compactMax.ToVector256Unsafe());
                var o = Vector256.Create((double)origin);
                if (direction == 0)
                {
                    var inside = Vector256.GreaterThanOrEqual(o, min) & Vector256.LessThanOrEqual(o, max);
                    near = Vector256.ConditionalSelect(inside, near, Vector256.Create(double.PositiveInfinity));
                    return;
                }
                var inv = Vector256.Create(inverse);
                var a = ((direction > 0 ? min : max) - o) * inv;
                var b = ((direction > 0 ? max : min) - o) * inv;
                near = Vector256.Max(near, a);
                far = Vector256.Min(far, b);
            }
        }

        private static bool IsFinite(Vector3 vector) =>
            float.IsFinite(vector.X) && float.IsFinite(vector.Y) && float.IsFinite(vector.Z);

        private int Build(List<Node> nodes, int start, int count, int depth)
        {
            var bounds = Bounds.Empty;
            var centers = Bounds.Empty;
            for (int i = start; i < start + count; i++)
            {
                bounds.Include(_triangleBounds[i]);
                centers.Include(_triangles[i].Center);
            }
            int index = nodes.Count;
            nodes.Add(default);
            if (count <= 2 || depth >= 48)
            {
                nodes[index] = new Node(bounds, start, count, -1, -1);
                return index;
            }
            // Surface-area bins separate spatially overlapping fixtures much
            // better than splitting equal triangle counts at the median.
            const int bins = 12;
            Span<Bounds> binBounds = stackalloc Bounds[bins];
            Span<int> binCounts = stackalloc int[bins];
            Span<Bounds> rightBounds = stackalloc Bounds[bins];
            Span<int> rightCounts = stackalloc int[bins];
            double bestCost = double.PositiveInfinity;
            int bestAxis = -1, bestBin = -1;
            for (int candidateAxis = 0; candidateAxis < 3; candidateAxis++)
            {
                float extent = centers.Max[candidateAxis] - centers.Min[candidateAxis];
                if (!(extent > 0) || !float.IsFinite(extent)) continue;
                binCounts.Clear();
                for (int b = 0; b < bins; b++) binBounds[b] = Bounds.Empty;
                for (int i = start; i < start + count; i++)
                {
                    ref readonly Triangle triangle = ref _triangles[i];
                    int b = Bin(triangle.Center[candidateAxis], centers.Min[candidateAxis], extent);
                    binCounts[b]++;
                    binBounds[b].Include(_triangleBounds[i]);
                }
                var suffixBounds = Bounds.Empty;
                int nRight = 0;
                for (int b = bins - 1; b >= 0; b--)
                {
                    if (binCounts[b] > 0) suffixBounds.Include(binBounds[b]);
                    nRight += binCounts[b];
                    rightBounds[b] = suffixBounds;
                    rightCounts[b] = nRight;
                }
                var leftBounds = Bounds.Empty;
                int nLeft = 0;
                for (int b = 0; b < bins - 1; b++)
                {
                    if (binCounts[b] > 0) leftBounds.Include(binBounds[b]);
                    nLeft += binCounts[b];
                    if (nLeft == 0 || rightCounts[b + 1] == 0) continue;
                    double cost = leftBounds.Area * nLeft + rightBounds[b + 1].Area * rightCounts[b + 1];
                    if (cost < bestCost) { bestCost = cost; bestAxis = candidateAxis; bestBin = b; }
                }
            }
            int half;
            if (bestAxis >= 0)
            {
                int pivot = start;
                float extent = centers.Max[bestAxis] - centers.Min[bestAxis];
                for (int i = start; i < start + count; i++)
                    if (Bin(_triangles[i].Center[bestAxis], centers.Min[bestAxis], extent) <= bestBin)
                    {
                        (_triangles[pivot], _triangles[i]) = (_triangles[i], _triangles[pivot]);
                        (_triangleBounds[pivot], _triangleBounds[i]) = (_triangleBounds[i], _triangleBounds[pivot]);
                        pivot++;
                    }
                half = pivot - start;
            }
            else half = count / 2;
            int left = Build(nodes, start, half, depth + 1);
            int right = Build(nodes, start + half, count - half, depth + 1);
            nodes[index] = new Node(bounds, 0, 0, left, right);
            return index;
        }

        private readonly record struct Node(Bounds Bounds, int Start, int Count, int Left, int Right);

        private static int Bin(float value, float min, float extent) => Math.Clamp((int)(((double)value - min) / extent * 12), 0, 11);

        private readonly struct Ray
        {
            public readonly Vector3 Origin, Direction;
            public readonly double InvX, InvY, InvZ;
            public Ray(Vector3 origin, Vector3 direction)
            {
                Origin = origin; Direction = direction;
                InvX = 1.0 / direction.X; InvY = 1.0 / direction.Y; InvZ = 1.0 / direction.Z;
            }
        }

        private readonly struct Triangle
        {
            public readonly Vector3 A, B, C, Center;

            public Triangle(Vector3 a, Vector3 b, Vector3 c)
            {
                A = a;
                B = b;
                C = c;
                Center = a / 3 + b / 3 + c / 3;
                if (!IsFinite(b - a) || !IsFinite(c - a))
                    throw new InvalidDataException("Triangle exceeds the coordinate range.");
            }
        }

        private readonly struct QueryTriangle
        {
            private readonly Vector3 A, E1, E2;
            public bool IsValid => IsFinite(A) && IsFinite(E1) && IsFinite(E2);
            public QueryTriangle(Triangle triangle)
            {
                A = triangle.A; E1 = triangle.B - triangle.A; E2 = triangle.C - triangle.A;
            }

            public bool Intersects(Vector3 origin, Vector3 direction)
            {
                // Double intermediates avoid overflow and reduce misses on long, shallow rays.
                Vector3 e1 = E1, e2 = E2;
                double px = (double)direction.Y * e2.Z - (double)direction.Z * e2.Y;
                double py = (double)direction.Z * e2.X - (double)direction.X * e2.Z;
                double pz = (double)direction.X * e2.Y - (double)direction.Y * e2.X;
                double determinant = e1.X * px + e1.Y * py + e1.Z * pz;
                if (determinant == 0)
                    return false;
                double tx = (double)origin.X - A.X, ty = (double)origin.Y - A.Y, tz = (double)origin.Z - A.Z;
                double u = (tx * px + ty * py + tz * pz) / determinant;
                if (u < 0 || u > 1)
                    return false;
                double qx = ty * e1.Z - tz * e1.Y;
                double qy = tz * e1.X - tx * e1.Z;
                double qz = tx * e1.Y - ty * e1.X;
                double v = (direction.X * qx + direction.Y * qy + direction.Z * qz) / determinant;
                if (v < 0 || u + v > 1)
                    return false;
                double t = (e2.X * qx + e2.Y * qy + e2.Z * qz) / determinant;
                return t > 0 && t < 1;
            }
        }

        /// <summary>Exact exported terrain triangles, indexed by their regular XY cells.</summary>
        private sealed partial class TerrainGrid
        {
            private const int Size = 256;
            private readonly QueryTriangle[] _faces;
            private readonly Bounds _bounds;
            public int TriangleCount => _faces.Length;
            private TerrainGrid(QueryTriangle[] faces, Bounds bounds) { _faces = faces; _bounds = bounds; }

            public static TerrainGrid TryCreate(List<Triangle> triangles)
            {
                if (triangles.Count != Size * Size * 2) return null;
                var bounds = Bounds.Empty;
                foreach (var t in triangles) { bounds.Include(t.A); bounds.Include(t.B); bounds.Include(t.C); }
                if (bounds.Max.X - bounds.Min.X != Size * 8 || bounds.Max.Z - bounds.Min.Z != Size * 8 ||
                    bounds.Min.X % 8 != 0 || bounds.Min.Z % 8 != 0) return null;
                var seen = new byte[Size * Size];
                var heights = new float[257 * 257];
                Array.Fill(heights, float.NaN);
                var faces = new QueryTriangle[triangles.Count];
                foreach (var t in triangles)
                {
                    int x = (int)Math.Floor(((double)t.Center.X - bounds.Min.X) / 8);
                    int z = (int)Math.Floor(((double)t.Center.Z - bounds.Min.Z) / 8);
                    if ((uint)x >= Size || (uint)z >= Size ||
                        !Corner(t.A, x, z, bounds, heights, out int a) ||
                        !Corner(t.B, x, z, bounds, heights, out int b) ||
                        !Corner(t.C, x, z, bounds, heights, out int c)) return null;
                    int corners = (1 << a) | (1 << b) | (1 << c);
                    int half = corners == 7 ? 0 : corners == 14 ? 1 : -1;
                    if (half < 0) return null;
                    int cell = z * Size + x;
                    if ((seen[cell] & (1 << half)) != 0) return null;
                    seen[cell] |= (byte)(1 << half);
                    faces[cell * 2 + half] = new QueryTriangle(t);
                }
                foreach (byte cell in seen) if (cell != 3) return null;
                return new TerrainGrid(faces, bounds);
            }

            private static bool Corner(Vector3 p, int x, int z, Bounds bounds, float[] heights, out int corner)
            {
                float dx = p.X - bounds.Min.X - x * 8, dz = p.Z - bounds.Min.Z - z * 8;
                corner = 0;
                if ((dx != 0 && dx != 8) || (dz != 0 && dz != 8)) return false;
                int vx = dx == 8 ? 1 : 0, vz = dz == 8 ? 1 : 0;
                corner = vx + vz * 2;
                int index = (z + vz) * 257 + x + vx;
                if (!float.IsNaN(heights[index]) && heights[index] != p.Y) return false;
                heights[index] = p.Y;
                return true;
            }

            public bool Intersects(Vector3 start, Vector3 direction)
            {
                double enter = 0, exit = 1;
                if (!Clip(start.X, direction.X, _bounds.Min.X, _bounds.Max.X, ref enter, ref exit) ||
                    !Clip(start.Y, direction.Y, _bounds.Min.Y, _bounds.Max.Y, ref enter, ref exit) ||
                    !Clip(start.Z, direction.Z, _bounds.Min.Z, _bounds.Max.Z, ref enter, ref exit)) return false;
                int x = Math.Clamp((int)Math.Floor(((double)start.X + direction.X * enter - _bounds.Min.X) / 8), 0, 255);
                int z = Math.Clamp((int)Math.Floor(((double)start.Z + direction.Z * enter - _bounds.Min.Z) / 8), 0, 255);
                int stepX = Math.Sign(direction.X), stepZ = Math.Sign(direction.Z);
                double invX = direction.X == 0 ? 0 : 1.0 / direction.X;
                double invZ = direction.Z == 0 ? 0 : 1.0 / direction.Z;
                bool xEdge = direction.X == 0 && (start.X - _bounds.Min.X) % 8 == 0;
                bool zEdge = direction.Z == 0 && (start.Z - _bounds.Min.Z) % 8 == 0;
                while ((uint)x < Size && (uint)z < Size)
                {
                    if (Cell(x, z, start, direction) ||
                        (xEdge && Cell(x - 1, z, start, direction)) ||
                        (zEdge && Cell(x, z - 1, start, direction)) ||
                        (xEdge && zEdge && Cell(x - 1, z - 1, start, direction))) return true;
                    double nextX = stepX == 0 ? double.PositiveInfinity : (_bounds.Min.X + (x + (stepX > 0 ? 1 : 0)) * 8.0 - start.X) * invX;
                    double nextZ = stepZ == 0 ? double.PositiveInfinity : (_bounds.Min.Z + (z + (stepZ > 0 ? 1 : 0)) * 8.0 - start.Z) * invZ;
                    if (Math.Min(nextX, nextZ) > exit) break;
                    if (nextX <= nextZ) x += stepX;
                    else z += stepZ;
                }
                return false;
            }

            private bool Cell(int x, int z, Vector3 start, Vector3 direction)
            {
                if ((uint)x >= Size || (uint)z >= Size) return false;
                int i = (z * Size + x) * 2;
                return _faces[i].Intersects(start, direction) || _faces[i + 1].Intersects(start, direction);
            }

            private static bool Clip(double origin, double direction, double min, double max, ref double enter, ref double exit)
            {
                if (direction == 0) return origin >= min && origin <= max;
                double a = (min - origin) / direction, b = (max - origin) / direction;
                enter = Math.Max(enter, Math.Min(a, b));
                exit = Math.Min(exit, Math.Max(a, b));
                return enter <= exit;
            }
        }

        private struct Bounds
        {
            public Vector3 Min, Max;
            public static Bounds Empty => new() { Min = new(float.PositiveInfinity), Max = new(float.NegativeInfinity) };
            public void Include(Vector3 point)
            {
                Min = Vector3.Min(Min, point);
                Max = Vector3.Max(Max, point);
            }

            public void Include(Bounds other)
            {
                Min = Vector3.Min(Min, other.Min);
                Max = Vector3.Max(Max, other.Max);
            }
            public readonly bool OverlapsSegmentBounds(Vector3 start, Vector3 end) =>
                !((start.X < Min.X && end.X < Min.X) || (start.X > Max.X && end.X > Max.X) ||
                  (start.Y < Min.Y && end.Y < Min.Y) || (start.Y > Max.Y && end.Y > Max.Y) ||
                  (start.Z < Min.Z && end.Z < Min.Z) || (start.Z > Max.Z && end.Z > Max.Z));
            public readonly double Area
            {
                get { Vector3 d = Max - Min; return 2 * ((double)d.X * d.Y + (double)d.Y * d.Z + (double)d.Z * d.X); }
            }

            public readonly bool Intersects(in Ray ray, out double near)
            {
                near = 0;
                double far = 1;
                return Clip(ray.Origin.X, ray.Direction.X, ray.InvX, Min.X, Max.X, ref near, ref far) &&
                    Clip(ray.Origin.Y, ray.Direction.Y, ray.InvY, Min.Y, Max.Y, ref near, ref far) &&
                    Clip(ray.Origin.Z, ray.Direction.Z, ray.InvZ, Min.Z, Max.Z, ref near, ref far);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static bool Clip(float origin, float direction, double inverse, float min, float max, ref double near, ref double far)
            {
                if (direction == 0) return origin >= min && origin <= max;
                double a = ((double)(direction > 0 ? min : max) - origin) * inverse;
                double b = ((double)(direction > 0 ? max : min) - origin) * inverse;
                // Conservative rounding keeps tangent candidates when replacing
                // repeated division with a precomputed reciprocal.
                const double padding = 8.881784197001252e-16;
                near = Math.Max(near, a - Math.Abs(a) * padding);
                far = Math.Min(far, b + Math.Abs(b) * padding);
                return near <= far;
            }
        }
    }
}
