using System;
using System.IO;
using System.Numerics;
using System.Text;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class LosCollisionMeshTests
{
    [Fact]
    public void ExactRayCacheSeparatesMeshesDirectionsAndChangedEndpoints()
    {
        var wall = Read(Wall);
        var elsewhere = Read(Wall.Replace("v 0", "v 10"));
        for (int i = 0; i < 100; i++)
        {
            Assert.True(wall.Intersects(new(-2, 0, 0), new(2, 0, 0)));
            Assert.False(elsewhere.Intersects(new(-2, 0, 0), new(2, 0, 0)));
            Assert.False(wall.Intersects(new(-2, 2, 0), new(2, 2, 0)));
            Assert.False(wall.Intersects(new(-2, 0, 0), new(-1, 0, 0)));
            Assert.True(wall.Intersects(new(2, 0, 0), new(-2, 0, 0)));
        }
    }

    [Fact]
    public void ExactRayCacheRemainsCorrectAcrossEvictionAndWorkerThreads()
    {
        var mesh = Read(Wall);
        System.Threading.Tasks.Parallel.For(0, 4, worker =>
        {
            for (int i = 0; i < 16000; i++)
            {
                float y = (i % 8000) / 2000f - 2;
                bool expected = y >= -1 && y <= 1;
                Assert.Equal(expected, mesh.Intersects(new(-2, y, 0), new(2, y, 0)));
            }
        });
    }

    [Fact]
    public void TerrainCellTraversalMatchesGeneralMeshIncludingGridEdgesAndOutsideOrigins()
    {
        var obj = new StringBuilder();
        for (int z = 0; z <= 256; z++)
        for (int x = 0; x <= 256; x++)
            obj.AppendLine($"v {x * 8} {(x * 37 + z * 19) % 61} {z * 8}");
        for (int z = 0; z < 256; z++)
        for (int x = 0; x < 256; x++)
        {
            int i = z * 257 + x + 1;
            obj.AppendLine($"f {i + 257} {i + 1} {i}");
            obj.AppendLine($"f {i + 257} {i + 258} {i + 1}");
        }
        string text = obj.ToString();
        var general = Read(text);
        var grid = Read("g terrain\n" + text);
        Assert.True(grid.UsesTerrainGrid);
        Assert.Equal(general.TriangleCount, grid.TriangleCount);
        var random = new Random(718023);
        for (int i = 0; i < 5000; i++)
        {
            Vector3 start = new(random.Next(-128, 2177), random.Next(-64, 129), random.Next(-128, 2177));
            Vector3 end = new(random.Next(-128, 2177), random.Next(-64, 129), random.Next(-128, 2177));
            if (i % 3 == 0) end.X = start.X = random.Next(257) * 8;
            if (i % 5 == 0) end.Z = start.Z = random.Next(257) * 8;
            Assert.Equal(general.Intersects(start, end), grid.Intersects(start, end));
            Assert.Equal(general.Intersects(end, start), grid.Intersects(end, start));
        }
        Assert.False(Read("g terrain\n" + Wall).UsesTerrainGrid);
    }

    [Fact]
    public void SpatialHierarchyMatchesExhaustiveTriangleChecks()
    {
        var random = new Random(719203);
        var all = new StringBuilder();
        var individual = new LosCollisionMesh[192];
        float Coordinate() => random.Next(-1000, 1001) / 10f;
        for (int i = 0; i < individual.Length; i++)
        {
            string vertices = FormattableString.Invariant($"v {Coordinate()} {Coordinate()} {Coordinate()}\nv {Coordinate()} {Coordinate()} {Coordinate()}\nv {Coordinate()} {Coordinate()} {Coordinate()}\n");
            individual[i] = Read(vertices + "f 1 2 3\n");
            all.Append(vertices).AppendLine($"f {i * 3 + 1} {i * 3 + 2} {i * 3 + 3}");
        }
        var mesh = Read(all.ToString());
        for (int i = 0; i < 5000; i++)
        {
            Vector3 start = new(Coordinate(), Coordinate(), Coordinate());
            Vector3 end = new(Coordinate(), Coordinate(), Coordinate());
            // Exercise parallel slabs as well as arbitrary directions.
            if (i % 3 == 0) end.X = start.X;
            if (i % 5 == 0) end.Y = start.Y;
            bool expected = false;
            foreach (var triangle in individual)
                if (triangle.Intersects(start, end)) { expected = true; break; }
            Assert.Equal(expected, mesh.Intersects(start, end));
        }
    }

    private const string Wall = "v 0 -1 -1\nv 0 1 -1\nv 0 1 1\nv 0 -1 1\nf 1 2 3 4\n";
    private static LosCollisionMesh Read(string obj) => LosCollisionMesh.Load(new StringReader(obj));

    [Fact]
    public void RepeatedQueriesDoNotAllocateManagedMemory()
    {
        var mesh = Read(Wall);
        Vector3 start = new(-2, 0, 0), end = new(2, 0, 0);
        for (int i = 0; i < 100; i++)
            mesh.Intersects(start, end);
        long before = GC.GetAllocatedBytesForCurrentThread();
        int hits = 0;
        for (int i = 0; i < 1000; i++)
            if (mesh.Intersects(start, end)) hits++;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(1000, hits);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void WallBlocksBothDirectionsButNotRaysAboveOrBesideIt()
    {
        var mesh = Read(Wall);
        Assert.True(mesh.Intersects(new(-2, 0, 0), new(2, 0, 0)));
        Assert.True(mesh.Intersects(new(2, 0, 0), new(-2, 0, 0)));
        Assert.False(mesh.Intersects(new(-2, 2, 0), new(2, 2, 0)));
        Assert.False(mesh.Intersects(new(-2, 0, 2), new(2, 0, 2)));
        Assert.False(mesh.Intersects(new(-2, 0, 0), new(-1, 0, 0)));
    }

    [Fact]
    public void FloorBlocksVerticalSightBetweenLevels()
    {
        var mesh = Read("v -2 0 -2\nv 2 0 -2\nv 2 0 2\nv -2 0 2\nf 1 2 3 4");
        Assert.True(mesh.Intersects(new(0, -1, 0), new(0, 1, 0)));
        Assert.False(mesh.Intersects(new(-1, 1, 0), new(1, 1, 0)));
    }

    [Fact]
    public void EndpointContactAndZeroLengthDoNotBlock()
    {
        var mesh = Read(Wall);
        Assert.False(mesh.Intersects(Vector3.Zero, new(2, 0, 0)));
        Assert.False(mesh.Intersects(new(-2, 0, 0), Vector3.Zero));
        Assert.False(mesh.Intersects(Vector3.Zero, Vector3.Zero));
        Assert.True(mesh.Intersects(new(-0.00001f, 0, 0), new(100, 0, 0)));
    }

    [Fact]
    public void ParserAcceptsWhitespaceCommentsNegativeAndSlashIndices()
    {
        var mesh = Read("# wall\n\tv\t0\t-1\t-1 # bottom\nv 0 1 -1\nv 0 1 1\nv 0 -1 1\nf -4/1/1 -3//1 -2 -1 # quad");
        Assert.Equal(2, mesh.TriangleCount);
        Assert.True(mesh.Intersects(new(-2, 0, 0), new(2, 0, 0)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("v NaN 0 0")]
    [InlineData("v Infinity 0 0")]
    [InlineData("v 1e999 0 0")]
    [InlineData("v 0 0")]
    [InlineData("v 0 0 0\nf 0 1 1")]
    [InlineData("v 0 0 0\nf 1 2 3")]
    [InlineData("v 0 0 0\nf -2 -1 -1")]
    [InlineData("v 0 0 0\nf 1 1")]
    public void MalformedOrEmptyGeometryIsRejected(string obj) => Assert.Throws<InvalidDataException>(() => Read(obj));

    [Fact]
    public void NonFiniteEndpointsAreRejected()
    {
        var mesh = Read(Wall);
        Assert.Throws<ArgumentException>(() => mesh.Intersects(new(float.NaN, 0, 0), Vector3.One));
    }

    [Fact]
    public void TraversalFindsTrianglesAcrossMultipleBranches()
    {
        var obj = new StringBuilder();
        for (int i = 0; i < 100; i++)
        {
            obj.AppendLine($"v {i * 3} -1 -1\nv {i * 3} 1 -1\nv {i * 3} 0 1");
            obj.AppendLine($"f {i * 3 + 1} {i * 3 + 2} {i * 3 + 3}");
        }
        var mesh = Read(obj.ToString());
        for (int i = 0; i < 100; i++)
        {
            Assert.True(mesh.Intersects(new(i * 3 - 1, 0, 0), new(i * 3 + 1, 0, 0)));
            Assert.False(mesh.Intersects(new(i * 3 + 0.5f, 0, 0), new(i * 3 + 1.5f, 0, 0)));
        }
    }
}
