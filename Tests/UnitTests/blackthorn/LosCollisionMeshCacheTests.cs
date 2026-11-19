using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class LosCollisionMeshCacheTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "blackthorn-los-cache-tests-" + Guid.NewGuid().ToString("N"));
    private const string Wall = "v 0 -1 -1\nv 0 1 -1\nv 0 1 1\nv 0 -1 1\nf 1 2 3 4\n";
    private string Source => Path.Combine(_directory, "wall.obj");
    private string Cache => Assert.Single(Directory.GetFiles(Path.Combine(_directory, LosCollisionMesh.CacheDirectoryName), "*.bin"));

    public LosCollisionMeshCacheTests()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Source, Wall);
    }

    [Fact]
    public void WarmLoadsReuseTheCacheAndKeepBothDirectionsIdentical()
    {
        var original = LosCollisionMesh.Load(Source);
        var cached = LosCollisionMesh.Load(Source);
        Assert.False(original.LoadedFromCache);
        Assert.True(cached.LoadedFromCache);
        Assert.Equal(original.TriangleCount, cached.TriangleCount);
        Compare(original, cached, -2, 2);
    }

    [Fact]
    public void ChangingSourceWithPreservedSizeAndTimestampInvalidatesTheCache()
    {
        LosCollisionMesh.Load(Source);
        DateTime stamp = File.GetLastWriteTimeUtc(Source);
        File.WriteAllText(Source, Wall.Replace("v 0", "v 5"));
        File.SetLastWriteTimeUtc(Source, stamp);
        var changed = LosCollisionMesh.Load(Source);
        Assert.False(changed.LoadedFromCache);
        Assert.False(changed.Intersects(new(-2, 0, 0), new(2, 0, 0)));
        Assert.True(changed.Intersects(new(4, 0, 0), new(6, 0, 0)));
        Assert.True(LosCollisionMesh.Load(Source).LoadedFromCache);
    }

    [Theory]
    [InlineData("checksum")]
    [InlineData("truncated")]
    [InlineData("version")]
    [InlineData("oversized-array")]
    [InlineData("cyclic-branch")]
    public void InvalidCachesFallBackToValidatedSourceAndAreRepaired(string corruption)
    {
        File.AppendAllText(Source, string.Concat(Enumerable.Repeat("f 1 2 3\n", 16)));
        var original = LosCollisionMesh.Load(Source);
        string cache = Cache;
        byte[] bytes = File.ReadAllBytes(cache);
        switch (corruption)
        {
            case "checksum": bytes[bytes.Length / 2] ^= 1; break;
            case "truncated": Array.Resize(ref bytes, 12); break;
            case "version": BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), int.MaxValue); break;
            case "oversized-array":
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(52), int.MaxValue);
                Rehash(bytes);
                break;
            case "cyclic-branch":
                // Header: 52 bytes, node count: 4; root bounds/start/count: 32.
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(88), 0);
                Rehash(bytes);
                break;
        }
        File.WriteAllBytes(cache, bytes);
        var repaired = LosCollisionMesh.Load(Source);
        Assert.False(repaired.LoadedFromCache);
        Assert.Equal(original.TriangleCount, repaired.TriangleCount);
        Compare(original, repaired, -2, 2);
        Assert.True(LosCollisionMesh.Load(Source).LoadedFromCache);
    }

    [Fact]
    public void MalformedChangedSourceCannotBeHiddenByAnOlderCache()
    {
        LosCollisionMesh.Load(Source);
        File.WriteAllText(Source, "v NaN 0 0\nf 1 2 3\n");
        Assert.Throws<InvalidDataException>(() => LosCollisionMesh.Load(Source));
    }

    [Fact]
    public void UnavailableCacheStorageDoesNotPreventLoadingValidatedSource()
    {
        File.WriteAllText(Path.Combine(_directory, LosCollisionMesh.CacheDirectoryName), "not a directory");
        var mesh = LosCollisionMesh.Load(Source);
        Assert.False(mesh.LoadedFromCache);
        Assert.True(mesh.Intersects(new(-2, 0, 0), new(2, 0, 0)));
    }

    [Fact]
    public void ReadOnlyCorruptCacheDoesNotPreventLoadingValidatedSource()
    {
        LosCollisionMesh.Load(Source);
        string cache = Cache;
        File.WriteAllText(cache, "corrupt cache");
        File.SetAttributes(cache, FileAttributes.ReadOnly);
        try
        {
            var mesh = LosCollisionMesh.Load(Source);
            Assert.False(mesh.LoadedFromCache);
            Assert.True(mesh.Intersects(new(-2, 0, 0), new(2, 0, 0)));
        }
        finally { File.SetAttributes(cache, FileAttributes.Normal); }
    }

    [Fact]
    public void ConcurrentColdLoadsPublishCompleteCachesWithoutLeavingTemporaryFiles()
    {
        Parallel.For(0, 8, _ =>
        {
            var mesh = LosCollisionMesh.Load(Source);
            Assert.True(mesh.Intersects(new(-2, 0, 0), new(2, 0, 0)));
        });
        Assert.True(LosCollisionMesh.Load(Source).LoadedFromCache);
        Assert.True(File.Exists(Cache));
        Assert.Empty(Directory.GetFiles(Path.Combine(_directory, LosCollisionMesh.CacheDirectoryName), "*.tmp"));
    }

    [Fact]
    public void TerrainGridRoundTripsWithoutChangingItsCellQueries()
    {
        var obj = new StringBuilder("g terrain\n");
        for (int z = 0; z <= 256; z++)
        for (int x = 0; x <= 256; x++)
            obj.AppendLine($"v {x * 8} {(x * 37 + z * 19) % 61} {z * 8}");
        for (int z = 0; z < 256; z++)
        for (int x = 0; x < 256; x++)
        {
            int i = z * 257 + x + 1;
            obj.AppendLine($"f {i + 257} {i + 1} {i}\nf {i + 257} {i + 258} {i + 1}");
        }
        File.WriteAllText(Source, obj.ToString());
        var original = LosCollisionMesh.Load(Source);
        var cached = LosCollisionMesh.Load(Source);
        Assert.True(original.UsesTerrainGrid);
        Assert.True(cached.LoadedFromCache);
        Assert.True(cached.UsesTerrainGrid);
        Compare(original, cached, -128, 2176);
    }

    private static void Rehash(byte[] bytes)
        => SHA256.HashData(bytes.AsSpan(0, bytes.Length - SHA256.HashSizeInBytes)).CopyTo(bytes.AsSpan(bytes.Length - SHA256.HashSizeInBytes));

    private static void Compare(LosCollisionMesh original, LosCollisionMesh cached, float min, float max)
    {
        var random = new Random(718023);
        Vector3 Point() => new(min + random.NextSingle() * (max - min), random.Next(-64, 128), min + random.NextSingle() * (max - min));
        for (int i = 0; i < 1000; i++)
        {
            Vector3 a = Point(), b = Point();
            Assert.Equal(original.Intersects(a, b), cached.Intersects(a, b));
            Assert.Equal(original.Intersects(b, a), cached.Intersects(b, a));
        }
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
