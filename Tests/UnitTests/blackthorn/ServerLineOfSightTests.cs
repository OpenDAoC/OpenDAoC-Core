using System;
using System.IO;
using System.Numerics;
using System.Text.Json;
using DOL.GS;

namespace Blackthorn.UnitTests;

[CollectionDefinition("Server LoS", DisableParallelization = true)]
public sealed class ServerLosCollection;

[Collection("Server LoS")]
public sealed class ServerLineOfSightTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "blackthorn-los-tests-" + Guid.NewGuid().ToString("N"));
    private const string ClearMesh = "v -10 -10 -10\nv -10 -9 -10\nv -10 -10 -9\nf 1 2 3\n";
    // World x=144, world z=0..64, world y=0..64.
    private const string WallMesh = "v 4.5 0 0\nv 4.5 2 0\nv 4.5 2 2\nv 4.5 0 2\nf 1 2 3 4\n";
    private static readonly Vector3 Start = new(16, 16, 32);
    private static readonly Vector3 End = new(272, 16, 32);
    private const int DoorId = 1976800123;

    public ServerLineOfSightTests()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "clear.obj"), ClearMesh);
        File.WriteAllText(Path.Combine(_directory, "wall.obj"), WallMesh);
        ServerLineOfSight.LoadDirectory(_directory);
    }

    [Fact]
    public void PlayerEyesUseAcceptedFractionalMovementAndRejectStaleCache()
    {
        var player = GamePlayer.CreateTestableGamePlayer();
        player.X = 652335; player.Y = 344558; player.Z = 5284;
        var movement = new PrecisePlayerMovement(player);
        player.movementComponent = movement;
        Vector3 precise = new(652335.4375f, 344558.71875f, 5284.3667f);
        movement.Cache(precise);
        Assert.Equal(precise + new Vector3(0, 0, 64), ServerLineOfSight.EyePosition(player));
        player.X++;
        Assert.Equal(new Vector3(player.X, player.Y, player.Z + 64), ServerLineOfSight.EyePosition(player));
        movement.ForceUpdatePosition();
        Assert.Equal(new Vector3(player.X, player.Y, player.Z + 64), ServerLineOfSight.EyePosition(player));
    }

    [Fact]
    public void DoorCollisionTransitionTimeChangesOnlyWhenStateChanges()
    {
        var door = new InteractiveDoor { CurrentRegion = ThreeZones() };
        Assert.True(door.CollisionStateChangedAt < 0);
        long before = Environment.TickCount64;
        door.State = eDoorState.Open;
        long changedAt = door.CollisionStateChangedAt;
        Assert.InRange(changedAt, before, Environment.TickCount64);
        door.State = eDoorState.Open;
        Assert.Equal(changedAt, door.CollisionStateChangedAt);
        door.State = eDoorState.Closed;
        Assert.InRange(door.CollisionStateChangedAt, changedAt, Environment.TickCount64);
    }

    [Fact]
    public void UnrepresentedRuntimeGeometryBlocksAnOtherwiseClearRay()
    {
        Region region = ThreeZones();
        WriteManifest(1);
        WriteManifest(2);
        WriteManifest(3);
        ServerLineOfSight.LoadDirectory(_directory);
        GameObject component = new GameNPC();
        ServerLosDynamicCoverage.Register(component, region.Zones[1]);
        try
        {
            Assert.False(ServerLineOfSight.HasLineOfSight(region, Start, End));
        }
        finally
        {
            ServerLosDynamicCoverage.Unregister(component);
        }
        Assert.True(ServerLineOfSight.HasLineOfSight(region, Start, End));
    }

    [Fact]
    public void MiddleZoneBlocksSightEvenWhenEndpointZonesAreClear()
    {
        Region region = ThreeZones();
        WriteManifest(1);
        WriteManifest(2, "wall.obj");
        WriteManifest(3);
        ServerLineOfSight.LoadDirectory(_directory);

        Assert.False(ServerLineOfSight.HasLineOfSight(region, Start, End));
        Assert.False(ServerLineOfSight.HasLineOfSight(region, End, Start));
        Assert.True(ServerLineOfSight.HasLineOfSight(region, Start with { Z = 96 }, End with { Z = 96 }));
    }

    [Fact]
    public void AdjacentLoadedZonesCoverTheEntireRayInEitherDirection()
    {
        Region region = ThreeZones();
        WriteManifest(1);
        WriteManifest(2);
        WriteManifest(3);
        ServerLineOfSight.LoadDirectory(_directory);

        Assert.True(ServerLineOfSight.HasLineOfSight(region, Start, End));
        Assert.True(ServerLineOfSight.HasLineOfSight(region, End, Start));
    }

    [Fact]
    public void MissingMiddleGeometryAndUncoveredWorldGapBothFailClosed()
    {
        Region region = ThreeZones();
        WriteManifest(1);
        WriteManifest(3);
        ServerLineOfSight.LoadDirectory(_directory);
        Assert.False(ServerLineOfSight.HasLineOfSight(region, Start, End));

        region.Zones.RemoveAt(1);
        Assert.False(ServerLineOfSight.HasLineOfSight(region, Start, End));
        Assert.False(ServerLineOfSight.HasLineOfSight(region, End, Start));
        Assert.False(ServerLineOfSight.HasLineOfSight(region, new(-1, 16, 32), Start));
    }

    [Theory]
    [InlineData("../wall.obj")]
    [InlineData("sub/wall.obj")]
    [InlineData("sub\\wall.obj")]
    [InlineData("wall.txt")]
    [InlineData("")]
    public void InvalidMeshReferencesCannotReplaceTheLoadedSnapshot(string filename)
    {
        Region region = ThreeZones();
        WriteManifest(1);
        WriteManifest(2);
        WriteManifest(3);
        ServerLineOfSight.LoadDirectory(_directory);
        WriteManifest(2, filename);

        Assert.Throws<InvalidDataException>(() => ServerLineOfSight.LoadDirectory(_directory));
        Assert.Equal(3, ServerLineOfSight.LoadedZoneCount);
        Assert.True(ServerLineOfSight.HasLineOfSight(region, Start, End));
    }

    [Fact]
    public void UnsupportedManifestAndMissingMeshLeavePreviousSnapshotUsable()
    {
        Region region = ThreeZones();
        WriteManifest(1);
        WriteManifest(2);
        WriteManifest(3);
        ServerLineOfSight.LoadDirectory(_directory);

        var manifest = Manifest(2);
        manifest.Coordinates = "zone-local";
        Write(manifest);
        Assert.Throws<InvalidDataException>(() => ServerLineOfSight.LoadDirectory(_directory));
        Assert.True(ServerLineOfSight.HasLineOfSight(region, Start, End));

        WriteManifest(2, "missing.obj");
        Assert.Throws<FileNotFoundException>(() => ServerLineOfSight.LoadDirectory(_directory));
        Assert.True(ServerLineOfSight.HasLineOfSight(region, Start, End));
    }

    [Fact]
    public void DuplicateZonesAndDoorIdsAreRejected()
    {
        WriteManifest(1);
        File.Copy(Path.Combine(_directory, "zone001.json"), Path.Combine(_directory, "zone-duplicate.json"));
        Assert.Throws<InvalidDataException>(() => ServerLineOfSight.LoadDirectory(_directory));
        File.Delete(Path.Combine(_directory, "zone-duplicate.json"));

        var manifest = Manifest(1);
        manifest.Doors = [Door(), Door()];
        Write(manifest);
        Assert.Throws<InvalidDataException>(() => ServerLineOfSight.LoadDirectory(_directory));
        Assert.Equal(0, ServerLineOfSight.LoadedZoneCount);
    }

    [Fact]
    public void LiveDoorStateChangesStationaryRayDespiteMeshCacheAndWrongInstanceCannotOpenIt()
    {
        Region region = ThreeZones();
        WriteManifest(1);
        var manifest = Manifest(2);
        manifest.Doors = [Door()];
        Write(manifest);
        WriteManifest(3);
        ServerLineOfSight.LoadDirectory(_directory);

        var door = new InteractiveDoor
        {
            DoorId = DoorId,
            CurrentRegion = region,
            X = 144,
            Y = 16,
            Z = 0,
            ObjectState = GameObject.eObjectState.Active
        };
        DoorMgr.RegisterDoor(door);
        try
        {
            Assert.False(ServerLineOfSight.HasLineOfSight(region, Start, End));
            door.State = eDoorState.Open;
            Assert.True(ServerLineOfSight.HasLineOfSight(region, Start, End));
            door.State = eDoorState.Closed;
            Assert.False(ServerLineOfSight.HasLineOfSight(region, Start, End));
            door.State = eDoorState.Open;
            door.CurrentRegion = ThreeZones();
            Assert.False(ServerLineOfSight.HasLineOfSight(region, Start, End));
        }
        finally
        {
            DoorMgr.UnregisterDoor(DoorId);
        }

        Assert.False(ServerLineOfSight.HasLineOfSight(region, Start, End));
    }

    [Fact]
    public void TargetDoorDoesNotOccludeItselfButStillBlocksOtherTargetsAndRawRays()
    {
        Region region = ThreeZones();
        WriteManifest(1); WriteManifest(3);
        var manifest = Manifest(2);
        manifest.Doors = [Door()];
        Write(manifest);
        ServerLineOfSight.LoadDirectory(_directory);
        var source = new GameNPC { CurrentRegion = region, X = 16, Y = 16, Z = -32, ObjectState = GameObject.eObjectState.Active };
        var target = new InteractiveDoor { DoorId = DoorId, CurrentRegion = region, X = 160, Y = 16, Z = -32, ObjectState = GameObject.eObjectState.Active };
        DoorMgr.RegisterDoor(target);
        try
        {
            Assert.True(ServerLineOfSight.HasLineOfSight(source, target));
            var behind = new GameNPC { CurrentRegion = region, X = target.X, Y = target.Y, Z = target.Z, ObjectState = GameObject.eObjectState.Active };
            Assert.False(ServerLineOfSight.HasLineOfSight(source, behind));
            Assert.False(ServerLineOfSight.HasLineOfSight(region, ServerLineOfSight.EyePosition(source), ServerLineOfSight.EyePosition(target)));
            var impostor = new InteractiveDoor { DoorId = DoorId, CurrentRegion = region, X = target.X, Y = target.Y, Z = target.Z, ObjectState = GameObject.eObjectState.Active };
            Assert.False(ServerLineOfSight.HasLineOfSight(source, impostor));
            manifest.StaticMesh = "wall.obj";
            Write(manifest);
            ServerLineOfSight.LoadDirectory(_directory);
            Assert.False(ServerLineOfSight.HasLineOfSight(source, target));
        }
        finally { DoorMgr.UnregisterDoor(DoorId); }
    }

    [Fact]
    public void AnotherClosedDoorStillOccludesTheSelectedDoor()
    {
        Region region = ThreeZones();
        WriteManifest(1); WriteManifest(3);
        File.WriteAllText(Path.Combine(_directory, "near-wall.obj"), WallMesh.Replace("4.5", "3"));
        var manifest = Manifest(2);
        manifest.Doors = [Door(), new() { Id = DoorId + 1, ClosedMesh = "near-wall.obj" }];
        Write(manifest);
        ServerLineOfSight.LoadDirectory(_directory);
        var source = new GameNPC { CurrentRegion = region, X = 16, Y = 16, Z = -32, ObjectState = GameObject.eObjectState.Active };
        var target = new InteractiveDoor { DoorId = DoorId, CurrentRegion = region, X = 160, Y = 16, Z = -32, ObjectState = GameObject.eObjectState.Active };
        var nearer = new InteractiveDoor { DoorId = DoorId + 1, CurrentRegion = region, X = 96, Y = 16, Z = -32, ObjectState = GameObject.eObjectState.Active };
        DoorMgr.RegisterDoor(target); DoorMgr.RegisterDoor(nearer);
        try
        {
            Assert.False(ServerLineOfSight.HasLineOfSight(source, target));
            nearer.State = eDoorState.Open;
            Assert.True(ServerLineOfSight.HasLineOfSight(source, target));
        }
        finally { DoorMgr.UnregisterDoor(DoorId); DoorMgr.UnregisterDoor(DoorId + 1); }
    }

    [Fact]
    public void OpenDoorCannotEraseStaticWallOrItsOwnOpenMesh()
    {
        Region region = ThreeZones();
        WriteManifest(1);
        WriteManifest(3);
        var manifest = Manifest(2, "wall.obj");
        manifest.Doors = [Door()];
        Write(manifest);
        var door = new InteractiveDoor { DoorId = DoorId, CurrentRegion = region, ObjectState = GameObject.eObjectState.Active };
        DoorMgr.RegisterDoor(door);
        try
        {
            door.State = eDoorState.Open;
            ServerLineOfSight.LoadDirectory(_directory);
            Assert.False(ServerLineOfSight.HasLineOfSight(region, Start, End));

            manifest.StaticMesh = "clear.obj";
            manifest.Doors[0].OpenMesh = "wall.obj";
            Write(manifest);
            ServerLineOfSight.LoadDirectory(_directory);
            Assert.False(ServerLineOfSight.HasLineOfSight(region, Start, End));
        }
        finally
        {
            DoorMgr.UnregisterDoor(DoorId);
        }
    }

    [Fact]
    public void CoordinatesSwapHeightAndScaleWithoutDiscardingWorldOffset()
    {
        Assert.Equal(new Vector3(100, 3, 200), ServerLineOfSight.ToMesh(new(3200, 6400, 96)));
        Assert.Equal(new Vector3(-1, -3, -2), ServerLineOfSight.ToMesh(new(-32, -64, -96)));
        Assert.False(ServerLineOfSight.HasLineOfSight(ThreeZones(), new(float.NaN, 1, 1), End));
    }

    private static Region ThreeZones()
    {
        Region region = new(new RegionData { Id = 321, Name = "LoS test", Description = "LoS test", Mobs = [] });
        for (ushort id = 1; id <= 3; id++)
            region.Zones.Add(new Zone(region, id, "test", (id - 1) * 96, 0, 96, 96, id, false, 0, false, 0, 0, 0, 0, 0, true));
        return region;
    }

    [Fact]
    public void ContainingZoneStillChecksOverlappingGeometryAndReloadInvalidatesCachedRays()
    {
        Region region = ThreeZones();
        region.Zones.Insert(0, new Zone(region, 4, "containing", 0, 0, 288, 96, 4, false, 0, false, 0, 0, 0, 0, 0, true));
        WriteManifest(1); WriteManifest(2, "wall.obj"); WriteManifest(3); WriteManifest(4);
        ServerLineOfSight.LoadDirectory(_directory);
        for (int i = 0; i < 100; i++) Assert.False(ServerLineOfSight.HasLineOfSight(region, Start, End));
        WriteManifest(2);
        ServerLineOfSight.LoadDirectory(_directory);
        for (int i = 0; i < 100; i++) Assert.True(ServerLineOfSight.HasLineOfSight(region, Start, End));
        File.Delete(Path.Combine(_directory, "zone002.json"));
        ServerLineOfSight.LoadDirectory(_directory);
        Assert.False(ServerLineOfSight.HasLineOfSight(region, Start, End));
    }

    [Fact]
    public void PartialExportsAndMissingReloadDirectoryCannotReplaceLiveGeometry()
    {
        WriteManifest(1);
        ServerLineOfSight.LoadDirectory(_directory);
        var incomplete = Manifest(1);
        incomplete.Complete = false;
        Write(incomplete);
        Assert.Throws<InvalidDataException>(() => ServerLineOfSight.LoadDirectory(_directory));
        Assert.Equal(1, ServerLineOfSight.LoadedZoneCount);
        Assert.Throws<DirectoryNotFoundException>(() => ServerLineOfSight.LoadDirectory(Path.Combine(_directory, "missing")));
        Assert.Equal(1, ServerLineOfSight.LoadedZoneCount);
    }

    [Fact]
    public void ManyZonesPublishTogetherAndMultipleWorkerFailuresPreserveThePreviousSnapshot()
    {
        for (ushort id = 1; id <= 48; id++) WriteManifest(id);
        ServerLineOfSight.LoadDirectory(_directory);
        Region region = ThreeZones();
        Assert.Equal(48, ServerLineOfSight.LoadedZoneCount);
        Assert.True(ServerLineOfSight.HasLineOfSight(region, Start, End));

        WriteManifest(2, "../wall.obj");
        WriteManifest(47, "../wall.obj");
        Assert.Throws<InvalidDataException>(() => ServerLineOfSight.LoadDirectory(_directory));
        Assert.Equal(48, ServerLineOfSight.LoadedZoneCount);
        Assert.True(ServerLineOfSight.HasLineOfSight(region, Start, End));

        WriteManifest(2, "wall.obj");
        WriteManifest(47);
        ServerLineOfSight.LoadDirectory(_directory);
        Assert.False(ServerLineOfSight.HasLineOfSight(region, Start, End));
    }

    private static ServerLineOfSight.Manifest Manifest(ushort id, string mesh = "clear.obj") => new()
    {
        Complete = true,
        Version = 1,
        Coordinates = "recast-world-1/32",
        ZoneId = id,
        StaticMesh = mesh,
        Doors = []
    };

    private static ServerLineOfSight.DoorManifest Door() => new() { Id = DoorId, ClosedMesh = "wall.obj" };
    private void WriteManifest(ushort id, string mesh = "clear.obj") => Write(Manifest(id, mesh));
    private void Write(ServerLineOfSight.Manifest manifest) =>
        File.WriteAllText(Path.Combine(_directory, $"zone{manifest.ZoneId:D3}.json"), JsonSerializer.Serialize(manifest));

    public void Dispose()
    {
        string emptyDirectory = Path.Combine(_directory, "empty");
        Directory.CreateDirectory(emptyDirectory);
        ServerLineOfSight.LoadDirectory(emptyDirectory);
        Directory.Delete(_directory, true);
    }

    private sealed class InteractiveDoor : GameDoorBase
    {
        public override bool CanBeOpenedViaInteraction => true;
    }

    private sealed class PrecisePlayerMovement(GamePlayer owner) : PlayerMovementComponent(owner)
    {
        internal void Cache(Vector3 position) => _ownerPosition = position;
    }
}
