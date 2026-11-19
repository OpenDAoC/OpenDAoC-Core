using System;
using System.IO;
using DOL.GS;

namespace Blackthorn.UnitTests;

[Collection("Server LoS")]
public sealed class ServerLosModelHeightsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "los-heights-" + Guid.NewGuid().ToString("N"));
    public ServerLosModelHeightsTests() => Directory.CreateDirectory(_directory);
    private string Asset => Path.Combine(_directory, "model-heights.json");

    [Fact]
    public void NativeModel920AndMaskedModelUseBothIntegerStages()
    {
        File.WriteAllText(Asset, "{\"Version\":1,\"Models\":[{\"Model\":920,\"Tall\":75},{\"Model\":1,\"Tall\":3}]}");
        var heights = ServerLosModelHeights.Load(Asset);
        Assert.Equal(60, heights.EyeHeight(920, 50));
        Assert.Equal(120, heights.EyeHeight(0x4000 | 920, 100));
        Assert.Equal(1, heights.EyeHeight(1, 34)); // floor(3*34/50)=2; floor(2*4/5)=1
        Assert.Equal(64, heights.EyeHeight(5, 50));
        Assert.Equal(64, heights.EyeHeight(920, 0));
    }

    [Theory]
    [InlineData("{\"Model\":1,\"Tall\":-1}")]
    [InlineData("{\"Model\":1,\"Tall\":32768}")]
    [InlineData("{\"Model\":16384,\"Tall\":75}")]
    [InlineData("{\"Model\":1,\"Tall\":75},{\"Model\":1,\"Tall\":75}")]
    [InlineData("{\"Model\":1,\"Tall\":75,\"FloatMin\":0,\"FloatMax\":1},{\"Model\":1,\"Tall\":75,\"FloatMin\":1,\"FloatMax\":2}")]
    public void RejectsInvalidEntries(string entries)
    {
        File.WriteAllText(Asset, "{\"Version\":1,\"Models\":[" + entries + "]}");
        Assert.Throws<InvalidDataException>(() => ServerLosModelHeights.Load(Asset));
    }

    [Fact]
    public void FloatingOffsetUsesStableHalfOpenMidpointAndFixedSignedValues()
    {
        File.WriteAllText(Asset, """{"Version":1,"Models":[{"Model":603,"Tall":40,"FloatMin":50,"FloatMax":62},{"Model":1,"Tall":75,"FloatMin":-9,"FloatMax":-9},{"Model":2,"Tall":75,"FloatMin":60,"FloatMax":60},{"Model":3,"Tall":75},{"Model":4,"Tall":75,"FloatMin":0,"FloatMax":10},{"Model":5,"Tall":75,"FloatMin":-4,"FloatMax":-3}]}""");
        var heights = ServerLosModelHeights.Load(Asset);
        Assert.Equal(35, heights.EyeHeight(603, 55));
        Assert.Equal(55, heights.VisualOffset(603));
        Assert.Equal(55, heights.VisualOffset(0x4000 | 603));
        Assert.Equal(-9, heights.VisualOffset(1));
        Assert.Equal(60, heights.VisualOffset(2));
        Assert.Equal(0, heights.VisualOffset(3));
        Assert.Equal(4, heights.VisualOffset(4));
        Assert.Equal(-4, heights.VisualOffset(5));
        Assert.Equal(0, heights.VisualOffset(9000));
        Assert.Equal(0, ServerLosModelHeights.Empty.VisualOffset(603));
        long before = GC.GetAllocatedBytesForCurrentThread();
        int sum = 0;
        for (int i = 0; i < 1000; i++) sum += heights.VisualOffset(603);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(55000, sum);
    }

    [Theory]
    [InlineData("\"FloatMin\":1")]
    [InlineData("\"FloatMax\":1")]
    [InlineData("\"FloatMin\":10,\"FloatMax\":9")]
    [InlineData("\"FloatMin\":-32769,\"FloatMax\":0")]
    [InlineData("\"FloatMin\":0,\"FloatMax\":32768")]
    [InlineData("\"FloatMin\":1.5,\"FloatMax\":2")]
    [InlineData("\"FloatMin\":null,\"FloatMax\":2")]
    public void RejectsInvalidFloatRanges(string fields)
    {
        File.WriteAllText(Asset, "{\"Version\":1,\"Models\":[{\"Model\":603,\"Tall\":40," + fields + "}]}");
        Assert.Throws<InvalidDataException>(() => ServerLosModelHeights.Load(Asset));
    }

    [Fact]
    public void ZeroMaximumDisablesFloatingLikeNativeCreate()
    {
        File.WriteAllText(Asset, """{"Version":1,"Models":[{"Model":1,"Tall":40,"FloatMin":-4,"FloatMax":0}]}""");
        Assert.Equal(0, ServerLosModelHeights.Load(Asset).VisualOffset(1));
    }

    [Fact]
    public void ProviderAddsUnscaledFloatingOffsetToNpcEyePosition()
    {
        File.WriteAllText(Asset, """{"Version":1,"Models":[{"Model":603,"Tall":40,"FloatMin":50,"FloatMax":62}]}""");
        ServerLineOfSight.LoadDirectory(_directory);
        var npc = new GameNPC { Model = 603, Size = 55, Z = 5027 };
        Assert.Equal(5117f, ServerLineOfSight.EyePosition(npc).Z);
        npc.Size = 110;
        Assert.Equal(5152f, ServerLineOfSight.EyePosition(npc).Z);
    }

    [Fact]
    public void InvalidReloadPreservesGeometryAndHeightSnapshot()
    {
        File.WriteAllText(Asset, "{\"Version\":1,\"Models\":[{\"Model\":920,\"Tall\":75}]}");
        File.WriteAllText(Path.Combine(_directory, "mesh.obj"), "v 0 0 0\nv 0 1 0\nv 1 0 0\nf 1 2 3\n");
        File.WriteAllText(Path.Combine(_directory, "zone001.json"), "{\"Complete\":true,\"Version\":1,\"Coordinates\":\"recast-world-1/32\",\"ZoneId\":1,\"StaticMesh\":\"mesh.obj\"}");
        ServerLineOfSight.LoadDirectory(_directory);
        var npc = new GameNPC { Model = 920, Size = 50, Z = 100 };
        Assert.Equal(160f, ServerLineOfSight.EyePosition(npc).Z);
        File.Delete(Path.Combine(_directory, "zone001.json"));
        File.WriteAllText(Asset, "{\"Version\":1,\"Models\":[{\"Model\":920,\"Tall\":75,\"FloatMin\":62,\"FloatMax\":50}]}");
        Assert.Throws<InvalidDataException>(() => ServerLineOfSight.LoadDirectory(_directory));
        Assert.Equal(1, ServerLineOfSight.LoadedZoneCount);
        Assert.Equal(160f, ServerLineOfSight.EyePosition(npc).Z);
        File.Delete(Asset);
        ServerLineOfSight.LoadDirectory(_directory);
        Assert.Equal(164f, ServerLineOfSight.EyePosition(npc).Z);
    }

    public void Dispose()
    {
        foreach (string path in Directory.EnumerateFiles(_directory)) File.Delete(path);
        ServerLineOfSight.LoadDirectory(_directory);
        Directory.Delete(_directory, recursive: true);
    }
}
