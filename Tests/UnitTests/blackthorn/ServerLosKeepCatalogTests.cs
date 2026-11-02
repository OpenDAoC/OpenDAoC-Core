using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;
using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;

namespace Blackthorn.UnitTests;

[Collection("Server LoS")]
public sealed class ServerLosKeepCatalogTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "keep-los-" + Guid.NewGuid().ToString("N"));
    private readonly List<GameKeepComponent> _registered = new();
    private const string Wall = "v 0 0 -4\nv 0 4 -4\nv 0 4 4\nv 0 0 4\nf 1 2 3 4\n";
    private const int DoorId = 705000001;
    public ServerLosKeepCatalogTests()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "wall.obj"), Wall);
        File.WriteAllText(Path.Combine(_directory, "offset.obj"), Wall.Replace("v 0 ", "v 4.6875 "));
        File.WriteAllText(Path.Combine(_directory, "open.obj"), Wall.Replace("v 0 ", "v 10 "));
    }

    [Fact]
    public void BenowycScreenshotRayHitsWallAtNativeDatTerrainHeight()
    {
        // Retained collider triangle from component 2 / 3-15degree-left.
        // CSV015's stale height (4480) placed this wall below the player's feet;
        // DAT015 and the live client's keep/terrain grids both give 4696.
        File.WriteAllText(Path.Combine(_directory, "benowyc.obj"),
            "v 8.030498 17.407127 -6.766094\nv 7.930727 19.595604 -5.758648\nv 10.519805 17.439342 -5.9377656\nf 1 2 3\n");
        var row = Row(2, mesh: "benowyc.obj");
        row.Skin = 1;
        var catalog = Load(row);
        Region region = new(new RegionData { Id = 239, Name = "Benowyc screenshot", Mobs = [] });
        Zone zone = new(region, 15, "Hadrians Wall", 598016, 286720, 65536, 65536, 15, false, 0, false, 0, 0, 0, 0, 0, true);
        region.Zones.Add(zone);
        var keep = new TestKeep { TestHeight = 2, CurrentRegion = region,
            DBKeep = new DbKeep { KeepID = 50, X = 653184, Y = 345569, Z = 4696, Heading = 813, Realm = 1, BaseLevel = 50 } };
        var component = new TestComponent { Keep = keep, ID = 2, Skin = 1, ComponentX = 4, ComponentY = -6,
            CurrentRegion = region, X = 652253, Y = 346121, Z = 4696, Health = 100, ObjectState = GameObject.eObjectState.Active };
        Register(component, zone, catalog);
        Vector3 source = new(652150, 346402, 5346), target = new(651329, 346416, 4731);
        ServerLosDynamicCoverage.PublishCatalog(catalog, (_, _, _) => 4480);
        Assert.False(Query(region, source, target, catalog));
        ServerLosDynamicCoverage.PublishCatalog(catalog, (_, _, _) => 4696);
        Assert.True(Query(region, source, target, catalog));
        Assert.True(Query(region, source, target with { Z = target.Z + 55 }, catalog)); // Floating fairy still cannot bypass the solid wall.
    }

    [Fact]
    public void SlotsIgnoredByTheClientDoNotCreatePhantomWalls()
    {
        var catalog = Load(Row(0));
        var (region, zone, component) = Fixture();
        component.ID = 32;
        Register(component, zone, catalog);
        Assert.False(Query(region, new(900, 1000, 164), new(1100, 1000, 164), catalog));
        Assert.False(ServerLosDynamicCoverage.IsUnsupported(zone));
    }

    [Fact]
    public void BenowycWindowClearsForFloatingPixieWithoutRemovingFrameCollision()
    {
        // Two real intact frame triangles hit by the old, too-low endpoint.
        File.WriteAllText(Path.Combine(_directory, "window.obj"),
            "v 9.0546255 11.054461 -4.5052266\nv 9.2471075 10.391387 -4.305777\nv 8.388054 11.05446 -4.7230725\nf 1 2 3\n" +
            "v 8.296028 10.29765 -5.5384808\nv 11.603323 3.4120889 -4.4346137\nv 9.609068 10.297772 -5.109362\nf 4 5 6\n");
        var row = Row(2, mesh: "window.obj");
        row.Skin = 1;
        var catalog = Load(row);
        Region region = new(new RegionData { Id = 239, Name = "Benowyc window", Mobs = [] });
        Zone zone = new(region, 15, "Hadrians Wall", 598016, 286720, 65536, 65536, 15, false, 0, false, 0, 0, 0, 0, 0, true);
        region.Zones.Add(zone);
        var keep = new TestKeep { TestHeight = 2, CurrentRegion = region,
            DBKeep = new DbKeep { KeepID = 50, X = 653184, Y = 345569, Z = 4696, Heading = 813, Realm = 1, BaseLevel = 50 } };
        var component = new TestComponent { Keep = keep, ID = 2, Skin = 1, ComponentX = 4, ComponentY = -6,
            CurrentRegion = region, X = 652253, Y = 346121, Z = 4696, Health = 100, ObjectState = GameObject.eObjectState.Active };
        Register(component, zone, catalog);
        ServerLosDynamicCoverage.PublishCatalog(catalog, (_, _, _) => 4696);
        Vector3 source = new(651779, 346469, 4760), target = new(652112, 346386, 5062);
        Assert.True(Query(region, source, target, catalog));
        for (int offset = 50; offset < 62; offset++)
            Assert.False(Query(region, source, target with { Z = target.Z + offset }, catalog));
    }

    [Fact]
    public void MerlonGrazeKeepsAcceptedFractionalPlayerCoordinates()
    {
        File.WriteAllText(Path.Combine(_directory, "merlon.obj"),
            "v 5.84744 18.462238 -1.5929618\nv 4.8628807 17.500614 -3.6272664\nv 4.317812 18.462234 -3.155002\nf 1 2 3\n" +
            "v 5.84744 18.462238 -1.5929618\nv 4.317812 18.462234 -3.155002\nv 4.3408794 20.672115 -3.2000422\nf 4 5 6\n");
        var row = Row(2, mesh: "merlon.obj"); row.Skin = 8;
        var catalog = Load(row);
        Region region = new(new RegionData { Id = 239, Name = "Benowyc merlon", Mobs = [] });
        Zone zone = new(region, 15, "Hadrians Wall", 598016, 286720, 65536, 65536, 15, false, 0, false, 0, 0, 0, 0, 0, true);
        region.Zones.Add(zone);
        var keep = new TestKeep { TestHeight = 2, CurrentRegion = region,
            DBKeep = new DbKeep { KeepID = 50, X = 653184, Y = 345569, Z = 4696, Heading = 813, Realm = 1, BaseLevel = 50 } };
        var component = new TestComponent { Keep = keep, ID = 3, Skin = 8, ComponentX = -6, ComponentY = -5, ComponentHeading = 1,
            CurrentRegion = region, X = 652481, Y = 344630, Z = 4696, Health = 100, ObjectState = GameObject.eObjectState.Active };
        Register(component, zone, catalog);
        ServerLosDynamicCoverage.PublishCatalog(catalog, (_, _, _) => 4696);
        Vector3 rounded = new(652335, 344558, 5348), exact = new(652335.4375f, 344558.71875f, 5348.3667f);
        Vector3 target = new(652246, 344437, 4786);
        Assert.True(Query(region, rounded, target, catalog));
        Assert.False(Query(region, exact, target, catalog));
        Assert.False(Query(region, exact, target with { Z = 4781 }, catalog)); // Actual client float=50; precision alone explains the difference.
    }

    [Fact]
    public void SupplementalKeepPatchBlocksStoneRayWithoutBlockingMerlonControl()
    {
        // Actual replacement collidee: 3smoothconvex_p00.nif, piece029 intact
        // faces 310/367 (zero-based) from the 2026-11-02 patched export. These
        // stone04 triangles are absent from the base-only exported collider.
        File.WriteAllText(Path.Combine(_directory, "patched-stone.obj"),
            "v 6.7669325 16.479809 -1.1845713\nv 7.199069 16.479904 -0.5210633\nv 6.7132306 16.684902 -0.23704529\nf 1 2 3\n" +
            "v 7.454667 14.201312 -0.14998817\nv 6.7669325 16.479809 -1.1845713\nv 6.76598 10.403476 -1.1838589\nf 4 5 6\n");
        var row = Row(2, mesh: "patched-stone.obj"); row.Skin = 8;
        var catalog = Load(row);
        Region region = new(new RegionData { Id = 239, Name = "Benowyc supplemental patch", Mobs = [] });
        Zone zone = new(region, 15, "Hadrians Wall", 598016, 286720, 65536, 65536, 15, false, 0, false, 0, 0, 0, 0, 0, true);
        region.Zones.Add(zone);
        var keep = new TestKeep { TestHeight = 2, CurrentRegion = region,
            DBKeep = new DbKeep { KeepID = 50, X = 653184, Y = 345569, Z = 4696, Heading = 813, Realm = 1, BaseLevel = 50 } };
        var component = new TestComponent { Keep = keep, ID = 3, Skin = 8, ComponentX = -6, ComponentY = -5, ComponentHeading = 1,
            CurrentRegion = region, X = 652481, Y = 344630, Z = 4696, Health = 100, ObjectState = GameObject.eObjectState.Active };
        Register(component, zone, catalog);
        ServerLosDynamicCoverage.PublishCatalog(catalog, (_, _, _) => 4696);
        Vector3 blockedSource = new(652269, 344655, 5347.0654f), target = new(652246, 344437, 4786);
        Assert.True(Query(region, blockedSource, target, catalog));
        Assert.True(Query(region, blockedSource, target with { Z = 4789 }, catalog)); // Measured native float58.
        Vector3 clearSource = new(652335.4375f, 344558.71875f, 5348.3667f);
        Assert.False(Query(region, clearSource, target, catalog));
        Assert.False(Query(region, clearSource, target with { Z = 4781 }, catalog)); // Measured native merlon float50.
    }

    [Fact]
    public void LiveDamageAndHeightChangesSelectMeshesWithoutMovingEndpoints()
    {
        var catalog = Load(Row(0), Row(1, empty: true));
        var (region, zone, component) = Fixture();
        Register(component, zone, catalog);
        Vector3 source = new(900, 1000, 164), target = new(1100, 1000, 164);
        Assert.True(Query(region, source, target, catalog));
        Assert.False(Query(region, source with { Z = 300 }, target with { Z = 300 }, catalog));
        component.Health = 0;
        Assert.False(Query(region, source, target, catalog));
        component.Health = 100;
        ((TestKeep)component.Keep).TestHeight = 1;
        Assert.False(Query(region, source, target, catalog));
        ((TestKeep)component.Keep).TestHeight = 2;
        Assert.True(Query(region, source, target, catalog)); // Missing new tier fails closed.
    }

    [Fact]
    public void RazedFlagsSelectHeightFourAndClimbWithoutMutatingStatus()
    {
        var rubble = Row(4, empty: true);
        rubble.ClimbMesh = "wall.obj";
        var catalog = Load(Row(0, empty: true), rubble);
        var (region, zone, original) = Fixture();
        original.Keep.DBKeep.Level = 1;
        var tower = new TestTower { DBKeep = original.Keep.DBKeep, CurrentRegion = region };
        var component = new TestComponent { Keep = tower, Skin = 0, X = 1000, Y = 1000, Z = 6000,
            CurrentRegion = region, Health = 100, Percentage = 10, ObjectState = GameObject.eObjectState.Active };
        component.IsRaized = true;
        Register(component, zone, catalog);
        Vector3 source = new(900, 1000, 164), target = new(1100, 1000, 164);
        Assert.True(Query(region, source, target, catalog)); // Flag6 includes climb, although Climbing itself is false.
        component.Percentage = 30;
        Assert.False(Query(region, source, target, catalog)); // Effective flag1, no rubble or climb.
        Assert.True(component.IsRaized); // Query never invokes the mutating Status getter.
    }

    [Fact]
    public void NativeHeightClampAndIntegerGroundingArePreserved()
    {
        var catalog = Load(Row(4));
        var (region, zone, component) = Fixture();
        ((TestKeep)component.Keep).TestHeight = 5;
        Register(component, zone, catalog);
        ServerLosDynamicCoverage.PublishCatalog(catalog, (_, _, _) => 100.9f);
        Assert.True(Query(region, new(900, 1000, 100.25f), new(1100, 1000, 100.25f), catalog));
    }

    [Theory]
    [InlineData(255)]
    [InlineData(511)]
    [InlineData(-257)]
    public void RegistrationUsesTerrainAtKeepCenterAndSignedGridPlacement(int gridX)
    {
        var catalog = Load(Row(0));
        var (region, zone, component) = Fixture();
        component.ComponentX = gridX; // Packet byte followed by native signed byte -1.
        Register(component, zone, catalog);
        Assert.True(Query(region, new(800, 1000, 164), new(900, 1000, 164), catalog));
        Assert.False(Query(region, new(950, 1000, 164), new(1050, 1000, 164), catalog));
        Assert.False(Query(region, new(800, 1000, 6064), new(900, 1000, 6064), catalog)); // DB keep Z is not the rendered base.
    }

    [Fact]
    public void ComponentRotationAndCrossZoneProtrusionAreIncluded()
    {
        var catalog = Load(Row(0, mesh: "offset.obj"));
        var (region, zone, component) = Fixture(900);
        Register(component, zone, catalog);
        Assert.True(Query(region, new(1020, 1000, 164), new(1080, 1000, 164), catalog));
        ServerLosDynamicCoverage.Unregister(component);
        component.ComponentHeading = 1;
        Register(component, zone, catalog);
        Assert.True(Query(region, new(900, 1120, 164), new(900, 1180, 164), catalog));
    }

    [Fact]
    public void CatalogReloadRebuildsGroundingAndStaleCatalogFailsClosed()
    {
        var first = Load(Row(0));
        var (region, zone, component) = Fixture();
        Register(component, zone, first);
        var second = Load(Row(0, empty: true));
        ServerLosDynamicCoverage.PublishCatalog(second, (_, _, _) => 200);
        Assert.True(Query(region, new(900, 1000, 164), new(1100, 1000, 164), first));
        Assert.False(Query(region, new(900, 1000, 164), new(1100, 1000, 164), second));
        ServerLosDynamicCoverage.PublishCatalog(first, (_, _, _) => 200);
        Assert.False(Query(region, new(900, 1000, 164), new(1100, 1000, 164), first));
        Assert.True(Query(region, new(900, 1000, 264), new(1100, 1000, 264), first));
    }

    [Fact]
    public void RegionIdentityAndUnregisterPreventStaleGeometry()
    {
        var catalog = Load(Row(0));
        var (region, zone, component) = Fixture();
        Register(component, zone, catalog);
        var (other, _, _) = Fixture();
        Vector3 source = new(900, 1000, 164), target = new(1100, 1000, 164);
        Assert.False(Query(other, source, target, catalog));
        ServerLosDynamicCoverage.Unregister(component);
        Assert.False(Query(region, source, target, catalog));
    }

    [Fact]
    public void MissingGroundingAndChangedAnchorsFailClosed()
    {
        var catalog = Load(Row(0, empty: true));
        var (region, zone, component) = Fixture();
        Register(component, zone, catalog);
        Vector3 source = new(900, 1000, 164), target = new(1100, 1000, 164);
        Assert.False(Query(region, source, target, catalog));
        component.ComponentHeading = 1;
        Assert.True(Query(region, source, target, catalog));
        component.ComponentHeading = 0;
        ServerLosDynamicCoverage.PublishCatalog(catalog, (_, _, _) => null);
        Assert.True(Query(region, source, target, catalog));
    }

    [Fact]
    public void DoorUsesLiveStateAndUnsupportedOpenOnlyBlocksSweptEnvelope()
    {
        var row = Row(0, empty: true);
        row.Doors = new[] { new ServerLosKeepCatalog.DoorData { Number = 1, ClosedMesh = "wall.obj", OpenSupported = true,
            OpenMesh = "open.obj", SweptBounds = new float[] { -12, -12, -12, 12, 12, 12 } } };
        var catalog = Load(row);
        var (region, zone, component) = Fixture();
        Register(component, zone, catalog);
        var door = new TestDoor { DoorId = DoorId, Component = component, CurrentRegion = region, ObjectState = GameObject.eObjectState.Active };
        DoorMgr.RegisterDoor(door);
        Vector3 source = new(900, 1000, 164), target = new(1100, 1000, 164);
        Assert.True(Query(region, source, target, catalog));
        door.Pose = eDoorState.Open;
        Assert.False(Query(region, source, target, catalog));
        Assert.True(Query(region, new(1250, 1000, 164), new(1400, 1000, 164), catalog)); // Open panel remains real collision.
        row.Doors[0].OpenSupported = false;
        var unsupported = Load(row);
        ServerLosDynamicCoverage.PublishCatalog(unsupported, (_, _, _) => 100);
        Assert.True(Query(region, source, target, unsupported));
        Assert.False(Query(region, new(1500, 1000, 164), new(1600, 1000, 164), unsupported));
        ServerLosDynamicCoverage.PublishCatalog(catalog, (_, _, _) => 100);
        door.ObjectState = GameObject.eObjectState.Inactive;
        Assert.True(Query(region, source, target, catalog));
        door.ObjectState = GameObject.eObjectState.Active;
        door.Component = Fixture().Item3;
        Assert.True(Query(region, source, target, catalog));
        door.Component = component;
        door.CurrentRegion = Fixture().Item1;
        Assert.True(Query(region, source, target, catalog));
    }

    [Fact]
    public void CoveredQueriesAllocateNothingAfterWarmup()
    {
        var catalog = Load(Row(0));
        var (region, zone, component) = Fixture();
        Register(component, zone, catalog);
        Vector3 source = new(900, 1000, 164), target = new(1100, 1000, 164);
        for (int i = 0; i < 100; i++) Query(region, source, target, catalog);
        long before = GC.GetAllocatedBytesForCurrentThread();
        bool blocked = false;
        for (int i = 0; i < 1000; i++) blocked |= Query(region, source, target, catalog);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(blocked);
        Assert.Equal(0, allocated);
    }

    [Theory]
    [InlineData("../wall.obj")]
    [InlineData("dir\\wall.obj")]
    [InlineData("wall.json")]
    public void InvalidAssetReferencesCannotLoad(string file)
    {
        var row = Row(0); row.IntactMesh = file;
        Assert.Throws<InvalidDataException>(() => Load(row));
    }

    [Fact]
    public void DuplicateKeysAndImplicitEmptyMeshesAreRejected()
    {
        Assert.Throws<InvalidDataException>(() => Load(Row(0), Row(0)));
        var row = Row(0); row.IntactMesh = null;
        Assert.Throws<InvalidDataException>(() => Load(row));
        File.Delete(Path.Combine(_directory, "keep-catalog.json"));
        Assert.Same(ServerLosKeepCatalog.Empty, ServerLosKeepCatalog.LoadDirectory(_directory));
    }

    private static ServerLosKeepCatalog.TemplateData Row(int height, bool empty = false, string mesh = "wall.obj") => new()
    {
        Skin = 0, Height = height, Supported = true, IntactMesh = empty ? null : mesh, IntactEmpty = empty,
        DestroyedEmpty = true, ClimbSupported = true
    };
    private ServerLosKeepCatalog Load(params ServerLosKeepCatalog.TemplateData[] rows)
    {
        File.WriteAllText(Path.Combine(_directory, "keep-catalog.json"), JsonSerializer.Serialize(new ServerLosKeepCatalog.Data
        { Version = 1, Coordinates = "keep-local-xyz-swizzle-1/32", Templates = rows }));
        return ServerLosKeepCatalog.LoadDirectory(_directory);
    }
    private void Register(GameKeepComponent component, Zone zone, ServerLosKeepCatalog catalog)
    {
        ServerLosDynamicCoverage.PublishCatalog(catalog, (_, _, _) => 100);
        ServerLosDynamicCoverage.Register(component, zone);
        _registered.Add(component);
    }
    private static bool Query(Region region, Vector3 source, Vector3 target, ServerLosKeepCatalog catalog) =>
        ServerLosDynamicCoverage.BlocksOrUnsupported(region, source, target, catalog);
    private static (Region, Zone, GameKeepComponent) Fixture(int keepX = 1000)
    {
        Region region = new(new RegionData { Id = 421, Name = "keep LoS test", Mobs = [] });
        Zone zone = new(region, 99, "origin", 0, 0, 1001, 2000, 99, false, 0, false, 0, 0, 0, 0, 0, true);
        region.Zones.Add(zone);
        region.Zones.Add(new Zone(region, 100, "neighbor", 1001, 0, 1000, 2000, 100, false, 0, false, 0, 0, 0, 0, 0, true));
        var keep = new TestKeep { DBKeep = new DbKeep { KeepID = 50, X = keepX, Y = 1000, Z = 6000, Heading = 0, Realm = 1, BaseLevel = 50 }, CurrentRegion = region };
        var component = new TestComponent { Keep = keep, ID = 0, Skin = 0, ComponentX = 0, ComponentY = 0,
            ComponentHeading = 0, X = keepX, Y = 1000, Z = 6000, CurrentRegion = region, Health = 100, ObjectState = GameObject.eObjectState.Active };
        return (region, zone, component);
    }
    private sealed class TestKeep : GameKeep
    {
        internal int TestHeight;
        public override int Height => TestHeight;
    }
    private sealed class TestTower : GameKeepTower
    {
        public override int Height => 0;
    }
    private sealed class TestComponent : GameKeepComponent
    {
        internal byte Percentage;
        public override int MaxHealth => 100;
        public override byte HealthPercent => Percentage;
    }
    private sealed class TestDoor : GameKeepDoor
    {
        internal eDoorState Pose = eDoorState.Closed;
        public override eDoorState State { get => Pose; set => Pose = value; }
        public override bool CanBeOpenedViaInteraction => true;
    }
    public void Dispose()
    {
        DoorMgr.UnregisterDoor(DoorId);
        foreach (GameKeepComponent component in _registered) ServerLosDynamicCoverage.Unregister(component);
        ServerLosDynamicCoverage.PublishCatalog(ServerLosKeepCatalog.Empty, null);
        foreach (string file in Directory.EnumerateFiles(_directory)) File.Delete(file);
        Directory.Delete(_directory);
    }
}
