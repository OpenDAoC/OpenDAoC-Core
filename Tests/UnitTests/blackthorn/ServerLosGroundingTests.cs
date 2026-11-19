using System;
using System.IO;
using System.Numerics;
using System.Text.Json;
using DOL.GS;

namespace Blackthorn.UnitTests;

[Collection("Server LoS")]
public sealed class ServerLosGroundingTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "los-grounding-" + Guid.NewGuid().ToString("N"));
    private string Asset => Path.Combine(_directory, "grounding.json");

    public ServerLosGroundingTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public void NativeWaterFloorLiftsEvenFlyingFeetButUnderwaterSkipsWater()
    {
        int[] water = new int[65536];
        water[0] = 2379;
        Write(2297, water);
        var ground = ServerLosGrounding.Load(Asset);
        Assert.Equal(2339f, ground.Lift(1100, 2100, 2300, false));
        Assert.Equal(2300f, ground.Lift(1100, 2100, 2300, true));
        Assert.Equal(2297f, ground.Lift(1100, 2100, 2000, true));
        Assert.Equal(2300f, ground.Lift(3000, 4000, 2300, false));
    }

    [Fact]
    public void TerrainRaisesBuriedFeetAndPreservesHigherBridgeOrFlyingFeet()
    {
        Write(2958);
        var ground = ServerLosGrounding.Load(Asset);
        Assert.Equal(2958f, ground.Lift(1100, 2100, 2768, false));
        Assert.Equal(2958f, ground.Lift(1100, 2100, 2958, false));
        Assert.Equal(4000f, ground.Lift(1100, 2100, 4000, false));
    }

    [Fact]
    public void InterpolatesBothSidesOfNativeAntiDiagonalRatherThanBilinear()
    {
        int[] heights = new int[65536];
        heights[1] = 100;
        heights[256] = 200;
        heights[257] = 800;
        Write(heights);
        var ground = ServerLosGrounding.Load(Asset);
        Assert.Equal(75f, ground.Lift(1064, 2064, -1, false));
        Assert.Equal(150f, ground.Lift(1128, 2128, -1, false));
        Assert.Equal(475f, ground.Lift(1192, 2192, -1, false));
        Assert.Equal(100f, ground.Lift(1256, 2000, -1, false));
        Assert.Equal(200f, ground.Lift(1000, 2256, -1, false));
    }

    [Fact]
    public void BoundsAreOriginRelativeAndExcludeUpperEdge()
    {
        Write(100);
        var ground = ServerLosGrounding.Load(Asset);
        Assert.Equal(100f, ground.Lift(1000, 2000, 1, false));
        Assert.Equal(100f, ground.Lift(66535, 67535, 1, false));
        Assert.Equal(1f, ground.Lift(999, 2000, 1, false));
        Assert.Equal(1f, ground.Lift(1000, 1999, 1, false));
        Assert.Equal(1f, ground.Lift(66536, 2000, 1, false));
        Assert.Equal(1f, ground.Lift(1000, 67536, 1, false));
    }

    [Fact]
    public void WaterUsesContainingGridCellWithoutInterpolation()
    {
        int[] water = new int[65536];
        water[0] = 200;
        water[1] = 400;
        Write(10, water);
        var ground = ServerLosGrounding.Load(Asset);
        Assert.Equal(160f, ground.Lift(1255, 2100, 20, false));
        Assert.Equal(360f, ground.Lift(1256, 2100, 20, false));
        Assert.Equal(20f, ground.Lift(1100, 2256, 20, false));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65535)]
    [InlineData(65537)]
    public void RejectsWrongTerrainSampleCount(int count)
    {
        Write(new int[count]);
        Assert.Throws<InvalidDataException>(() => ServerLosGrounding.Load(Asset));
    }

    [Fact]
    public void RejectsUnsupportedVersionAndWrongWaterCellCount()
    {
        Write(0, version: 2);
        Assert.Throws<InvalidDataException>(() => ServerLosGrounding.Load(Asset));
        Write(0, new int[65535]);
        Assert.Throws<InvalidDataException>(() => ServerLosGrounding.Load(Asset));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(65536)]
    public void RejectsInvalidTerrainOrWaterHeight(int height)
    {
        Write(height);
        Assert.Throws<InvalidDataException>(() => ServerLosGrounding.Load(Asset));
        int[] water = new int[65536];
        water[0] = height;
        Write(0, water);
        Assert.Throws<InvalidDataException>(() => ServerLosGrounding.Load(Asset));
    }

    [Fact]
    public void RejectsNaNAndMalformedJson()
    {
        Write(0);
        File.WriteAllText(Asset, File.ReadAllText(Asset).Replace("\"Heights\":[0,", "\"Heights\":[NaN,"));
        Assert.Throws<JsonException>(() => ServerLosGrounding.Load(Asset));
        File.WriteAllText(Asset, "{");
        Assert.Throws<JsonException>(() => ServerLosGrounding.Load(Asset));
    }

    [Fact]
    public void EyePositionLiftsFlyingNpcsButSkipsWaterForUnderwaterFlagsAndNeverLiftsPlayers()
    {
        int[] water = new int[65536];
        water[0] = 2379;
        Write(2297, water);
        WriteManifest("grounding.json");
        File.WriteAllText(Path.Combine(_directory, "model-heights.json"), "{\"Version\":1,\"Models\":[{\"Model\":920,\"Tall\":75}]}");
        ServerLineOfSight.LoadDirectory(_directory);
        Region region = FixtureRegion();
        var npc = new TestNpc { CurrentRegion = region, X = 1100, Y = 2100, Z = 2300, Model = 920, Size = 50, Flags = GameNPC.eFlags.FLYING };
        Assert.Same(region.Zones[0], npc.CurrentZone);
        Assert.Equal(2399f, ServerLineOfSight.EyePosition(npc).Z);
        npc.Model = 0x8000 | 920;
        Assert.Equal(2360f, ServerLineOfSight.EyePosition(npc).Z);
        npc.Model = 920;
        npc.Underwater = true;
        Assert.Equal(2360f, ServerLineOfSight.EyePosition(npc).Z);
        npc.Z = 2200;
        Assert.Equal(2357f, ServerLineOfSight.EyePosition(npc).Z); // Underwater still lifts to terrain.
        GamePlayer player = GamePlayer.CreateTestableGamePlayer();
        player.CurrentRegion = region;
        player.X = 1100; player.Y = 2100; player.Z = 2200;
        Assert.Equal(2264f, ServerLineOfSight.EyePosition(player).Z);
    }

    [Theory]
    [InlineData("")]
    [InlineData("../grounding.json")]
    [InlineData("sub/grounding.json")]
    [InlineData("sub\\grounding.json")]
    [InlineData("grounding.txt")]
    public void RejectsUnsafeOrUnsupportedGroundingReference(string reference)
    {
        WriteManifest(reference);
        Assert.Throws<InvalidDataException>(() => ServerLineOfSight.LoadDirectory(_directory));
    }

    [Fact]
    public void MissingReferencedGroundingCannotPublishZone()
    {
        WriteManifest("missing.json");
        Assert.Throws<FileNotFoundException>(() => ServerLineOfSight.LoadDirectory(_directory));
    }

    [Fact]
    public void InvalidGroundingReloadPreservesPublishedZoneSnapshot()
    {
        Write(100);
        File.WriteAllText(Path.Combine(_directory, "mesh.obj"), "v 0 0 0\nv 0 1 0\nv 1 0 0\nf 1 2 3\n");
        string manifest = Path.Combine(_directory, "zone001.json");
        File.WriteAllText(manifest, "{\"Complete\":true,\"Version\":1,\"Coordinates\":\"recast-world-1/32\",\"ZoneId\":1,\"StaticMesh\":\"mesh.obj\",\"Grounding\":\"grounding.json\"}");
        ServerLineOfSight.LoadDirectory(_directory);
        Assert.Equal(1, ServerLineOfSight.LoadedZoneCount);
        Region region = new(new RegionData { Id = 321, Name = "grounding test", Description = "grounding test", Mobs = [] });
        region.Zones.Add(new Zone(region, 1, "test", 1000, 2000, 65536, 65536, 1, false, 0, false, 0, 0, 0, 0, 0, true));
        Vector3 source = new(1100, 2100, 500), target = new(1200, 2200, 500);
        Assert.True(ServerLineOfSight.HasLineOfSight(region, source, target));
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("\"ZoneId\":1", "\"ZoneId\":2"));
        Write(new int[1]);
        Assert.Throws<InvalidDataException>(() => ServerLineOfSight.LoadDirectory(_directory));
        Assert.Equal(1, ServerLineOfSight.LoadedZoneCount);
        Assert.True(ServerLineOfSight.HasLineOfSight(region, source, target));
    }

    private void Write(int height, int[] water = null, int version = 1)
    {
        int[] samples = new int[65536];
        Array.Fill(samples, height);
        Write(samples, water, version);
    }

    private void Write(int[] heights, int[] water = null, int version = 1) => File.WriteAllText(Asset,
        JsonSerializer.Serialize(new { Version = version, OriginX = 1000, OriginY = 2000, Heights = heights, WaterHeights = water ?? new int[65536] }));

    private void WriteManifest(string grounding)
    {
        File.WriteAllText(Path.Combine(_directory, "mesh.obj"), "v 0 0 0\nv 0 1 0\nv 1 0 0\nf 1 2 3\n");
        File.WriteAllText(Path.Combine(_directory, "zone001.json"), JsonSerializer.Serialize(new
        {
            Complete = true, Version = 1, Coordinates = "recast-world-1/32", ZoneId = 1,
            StaticMesh = "mesh.obj", Grounding = grounding
        }));
    }

    private static Region FixtureRegion()
    {
        Region region = new(new RegionData { Id = 321, Name = "grounding test", Description = "grounding test", Mobs = [] });
        region.Zones.Add(new Zone(region, 1, "test", 1000, 2000, 65536, 65536, 1, false, 0, false, 0, 0, 0, 0, 0, true));
        return region;
    }

    private sealed class TestNpc : GameNPC
    {
        internal bool Underwater;
        internal int UnderwaterChecks;
        public override bool IsUnderwater { get { UnderwaterChecks++; return Underwater; } }
    }

    [Fact]
    public void UnderwaterStateIsQueriedOnlyWhenItCanChangeTheEyePosition()
    {
        int[] water = new int[65536];
        Write(100, water); WriteManifest("grounding.json");
        ServerLineOfSight.LoadDirectory(_directory);
        var npc = new TestNpc { CurrentRegion = FixtureRegion(), X = 1100, Y = 2100, Z = 1000, Model = 920, Size = 50 };
        Assert.Equal(1064f, ServerLineOfSight.EyePosition(npc).Z);
        Assert.Equal(0, npc.UnderwaterChecks);
        water[0] = 1500;
        Write(100, water); ServerLineOfSight.LoadDirectory(_directory);
        Assert.Equal(1524f, ServerLineOfSight.EyePosition(npc).Z);
        Assert.Equal(1, npc.UnderwaterChecks);
        npc.Underwater = true;
        Assert.Equal(1064f, ServerLineOfSight.EyePosition(npc).Z);
        Assert.Equal(2, npc.UnderwaterChecks);
        Write(2000, water); ServerLineOfSight.LoadDirectory(_directory);
        Assert.Equal(2064f, ServerLineOfSight.EyePosition(npc).Z);
        Assert.Equal(2, npc.UnderwaterChecks);
    }

    public void Dispose()
    {
        foreach (string path in Directory.EnumerateFiles(_directory)) File.Delete(path);
        ServerLineOfSight.LoadDirectory(_directory);
        Directory.Delete(_directory, recursive: true);
    }
}
