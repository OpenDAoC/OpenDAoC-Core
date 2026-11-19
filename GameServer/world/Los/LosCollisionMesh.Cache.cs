using System;
using System.Buffers;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace DOL.GS;

internal sealed partial class LosCollisionMesh
{
    // Cached bytes share the source assets' trust boundary. Keep them beside the
    // meshes, never in a globally writable temp directory. Version the native
    // value-type layout; SIMD-specific wide nodes are rebuilt on this machine.
    private const long CacheMagic = 0x314853454D534F4C;
    // Bump this when parser validation, triangle arithmetic or hierarchy layout changes.
    private const int CacheVersion = 1;
    internal const string CacheDirectoryName = ".los-cache";
    internal bool LoadedFromCache { get; }

    private static LosCollisionMesh LoadWithCache(string path, FileStream source)
    {
        if (!BitConverter.IsLittleEndian) return ReadSource(source);
        string directory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), CacheDirectoryName);
        try { Directory.CreateDirectory(directory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ReadSource(source);
        }

        byte[] sourceHash = HashSource(source);
        string cachePath = Path.Combine(directory, Path.GetFileName(path) + ".v" + CacheVersion + "." + Convert.ToHexString(sourceHash) + ".bin");
        try
        {
            using var file = new FileStream(cachePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                16 * 1024, FileOptions.SequentialScan);
            return ReadCache(file, sourceHash);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            // A missing, outdated, interrupted or corrupt cache never changes
            // collision policy: parse and validate the original mesh as before.
        }

        source.Position = 0;
        LosCollisionMesh mesh = ReadSource(source);
        string temporary = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                16 * 1024, FileOptions.SequentialScan))
            using (var hash = SHA256.Create())
            {
                using (var payload = new CryptoStream(file, hash, CryptoStreamMode.Write, leaveOpen: true))
                using (var writer = new BinaryWriter(payload, Encoding.UTF8, leaveOpen: true))
                {
                    writer.Write(CacheMagic);
                    writer.Write(CacheVersion);
                    writer.Write(sourceHash);
                    writer.Write(Unsafe.SizeOf<Node>());
                    writer.Write(Unsafe.SizeOf<QueryTriangle>());
                    WriteArray(writer, mesh._nodes);
                    WriteArray(writer, mesh._queryTriangles);
                    writer.Write(mesh._terrain != null);
                    mesh._terrain?.WriteCache(writer);
                    writer.Flush();
                    payload.FlushFinalBlock();
                }
                file.Write(hash.Hash);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, cachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Asset directories may be read-only. Caching is an optimization;
            // the already validated in-memory mesh remains usable.
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return mesh;
    }

    private static byte[] HashSource(Stream source)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            int read;
            while ((read = source.Read(buffer.AsSpan())) != 0) hash.AppendData(buffer.AsSpan(0, read));
            return hash.GetHashAndReset();
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static LosCollisionMesh ReadCache(FileStream file, byte[] sourceHash)
    {
        if (!BitConverter.IsLittleEndian || file.Length < 64) throw new InvalidDataException("Unsupported LoS cache.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var payload = new CacheReadStream(file, file.Length - SHA256.HashSizeInBytes, hash);
        using var reader = new BinaryReader(payload, Encoding.UTF8, leaveOpen: true);
        if (reader.ReadInt64() != CacheMagic || reader.ReadInt32() != CacheVersion ||
            !reader.ReadBytes(SHA256.HashSizeInBytes).AsSpan().SequenceEqual(sourceHash) ||
            reader.ReadInt32() != Unsafe.SizeOf<Node>() || reader.ReadInt32() != Unsafe.SizeOf<QueryTriangle>())
            throw new InvalidDataException("Unsupported LoS cache layout.");
        Node[] nodes = ReadArray<Node>(reader);
        QueryTriangle[] triangles = ReadArray<QueryTriangle>(reader);
        TerrainGrid terrain = reader.ReadBoolean() ? TerrainGrid.ReadCache(reader) : null;
        if (payload.Position != payload.Length) throw new InvalidDataException("Unexpected LoS cache data.");
        Span<byte> expected = stackalloc byte[SHA256.HashSizeInBytes];
        file.ReadExactly(expected);
        if (!CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), expected))
            throw new InvalidDataException("Invalid LoS cache checksum.");
        return new LosCollisionMesh(nodes, triangles, terrain);
    }

    private LosCollisionMesh(Node[] nodes, QueryTriangle[] triangles, TerrainGrid terrain)
    {
        if (triangles.Length == 0 ? nodes.Length != 0 || terrain == null : nodes.Length == 0)
            throw new InvalidDataException("Empty LoS cache geometry.");
        ValidateTriangles(triangles);
        int[] depths = new int[nodes.Length];
        if (depths.Length > 0) depths[0] = 1;
        int nextTriangle = 0;
        for (int i = 0; i < nodes.Length; i++)
        {
            Node node = nodes[i];
            if (depths[i] == 0 || !ValidBounds(node.Bounds)) throw new InvalidDataException("Invalid LoS cache hierarchy.");
            if (node.Count > 0)
            {
                if (node.Start != nextTriangle || node.Count > triangles.Length - nextTriangle || node.Left != -1 || node.Right != -1)
                    throw new InvalidDataException("Invalid LoS cache leaf.");
                nextTriangle += node.Count;
            }
            else
            {
                if (node.Count != 0 || depths[i] >= 49 || node.Left <= i || node.Right <= i ||
                    node.Left >= nodes.Length || node.Right >= nodes.Length || node.Left == node.Right ||
                    depths[node.Left] != 0 || depths[node.Right] != 0)
                    throw new InvalidDataException("Invalid LoS cache branch.");
                if (!Contains(node.Bounds, nodes[node.Left].Bounds) || !Contains(node.Bounds, nodes[node.Right].Bounds))
                    throw new InvalidDataException("Invalid LoS cache child bounds.");
                depths[node.Left] = depths[node.Right] = depths[i] + 1;
            }
        }
        if (nextTriangle != triangles.Length) throw new InvalidDataException("Incomplete LoS cache hierarchy.");
        _nodes = nodes;
        _queryTriangles = triangles;
        _terrain = terrain;
        if (nodes.Length > 0 && Vector256Supported() && nodes[0].Count == 0)
            _wideNodes = BuildWideNodes();
        LoadedFromCache = true;
    }

    private static bool Vector256Supported() => System.Runtime.Intrinsics.Vector256.IsHardwareAccelerated;
    private static bool ValidBounds(Bounds bounds) => IsFinite(bounds.Min) && IsFinite(bounds.Max) &&
        bounds.Min.X <= bounds.Max.X && bounds.Min.Y <= bounds.Max.Y && bounds.Min.Z <= bounds.Max.Z;
    private static bool Contains(Bounds parent, Bounds child) =>
        Vector3.Min(parent.Min, child.Min) == parent.Min && Vector3.Max(parent.Max, child.Max) == parent.Max;

    private static void ValidateTriangles(QueryTriangle[] triangles)
    {
        foreach (QueryTriangle triangle in triangles)
            if (!triangle.IsValid) throw new InvalidDataException("Invalid LoS cache triangle.");
    }

    private static void WriteArray<T>(BinaryWriter writer, T[] values) where T : unmanaged
    {
        writer.Write(values.Length);
        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(values.AsSpan());
        while (!bytes.IsEmpty)
        {
            int count = Math.Min(bytes.Length, 64 * 1024);
            writer.BaseStream.Write(bytes[..count]);
            bytes = bytes[count..];
        }
    }

    private static T[] ReadArray<T>(BinaryReader reader) where T : unmanaged
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / Unsafe.SizeOf<T>())
            throw new InvalidDataException("Invalid LoS cache array size.");
        T[] values = new T[count];
        reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(values.AsSpan()));
        return values;
    }

    private sealed partial class TerrainGrid
    {
        internal void WriteCache(BinaryWriter writer)
        {
            WriteArray(writer, new[] { _bounds });
            WriteArray(writer, _faces);
        }
        internal static TerrainGrid ReadCache(BinaryReader reader)
        {
            Bounds[] bounds = ReadArray<Bounds>(reader);
            QueryTriangle[] faces = ReadArray<QueryTriangle>(reader);
            if (bounds.Length != 1 || !ValidBounds(bounds[0]) || faces.Length != Size * Size * 2 ||
                bounds[0].Max.X - bounds[0].Min.X != Size * 8 || bounds[0].Max.Z - bounds[0].Min.Z != Size * 8 ||
                bounds[0].Min.X % 8 != 0 || bounds[0].Min.Z % 8 != 0)
                throw new InvalidDataException("Invalid LoS terrain cache.");
            ValidateTriangles(faces);
            return new TerrainGrid(faces, bounds[0]);
        }
    }

    private sealed class CacheReadStream(Stream source, long length, IncrementalHash hash) : Stream
    {
        private long _remaining = length;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => length - _remaining; set => throw new NotSupportedException(); }
        public override int Read(Span<byte> buffer)
        {
            int count = source.Read(buffer[..(int)Math.Min(buffer.Length, _remaining)]);
            hash.AppendData(buffer[..count]);
            _remaining -= count;
            return count;
        }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
