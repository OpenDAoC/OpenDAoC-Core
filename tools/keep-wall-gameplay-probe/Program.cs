using System.Numerics;
using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;

// Deliberately no GameServer.Start(), database, network listener or live world.
// Run in a scratch directory with navmesh/ pointing to the generated assets.
DOL.Logging.LoggerManager.InitializeWithExplicitLibrary(string.Empty, DOL.Logging.LogLibrary.Console);
Properties.ENABLE_KEEP_WALL_PATHFINDING = true;
var region = new Region(new RegionData { Id = 241, Name = "keep-state-probe", Description = "keep-state-probe", Mobs = [] });
var zone = new Zone(region, 214, "Emain Macha", 51 * 8192, 35 * 8192, 65536, 65536,
    214, false, 0, false, 0, 0, 0, 0, 0, true);
region.Zones.Add(zone);
var manager = PathfindingProvider.LocalPathfindingMgr;
PathfindingProvider.SetPathfindingMgr(manager);
LocalPathfindingMgr.LoadNavMesh(zone);
if (!manager.HasNavmesh(zone)) throw new InvalidOperationException("Zone 214 mesh did not load.");
var keep = new GameKeep { DBKeep = new DbKeep { KeepID = 100 } };
var door = new ProbeDoor { DoorId = 214082801, X = 425879, Y = 319995, Z = 4421, CurrentRegion = region };
if (!manager.RegisterDoor(door)) throw new InvalidOperationException("Postern door registration failed.");
var wall = new ProbeWall { Keep = keep, ID = 6, Skin = 1, X = 426753, Y = 319896, Z = 4320, CurrentRegion = region };
wall.Health = 100;
if (!manager.RegisterKeepWall(wall)) throw new InvalidOperationException("Wall registration failed.");
Vector3 position = new(426783, 319855, 4417);
Vector3 start = new(426562.9f, 319786, 4329.6f), end = new(426943.97f, 320006, 4329.6f);
var npc = new ProbeNpc { CurrentRegion = region, X = (int)start.X, Y = (int)start.Y, Z = (int)start.Z };
var pathfinder = new Pathfinder(npc);
var before = pathfinder.GetNextStep(zone, start, end);
long revision = manager.GetNavigationRevision(zone);
wall.Health = 0; // Real gameplay health setter -> provider -> native tile replacement.
if (manager.GetNavigationRevision(zone) <= revision) throw new InvalidOperationException("Breach did not invalidate NPC paths.");
Vector3 cursor = start;
for (int i = 0; i < 100 && Vector3.Distance(cursor, end) > 2; i++)
{
    var step = pathfinder.GetNextStep(zone, cursor, end);
    if (step.NextNode is not Vector3 next) throw new InvalidOperationException($"Pathfinder rejected breach at {cursor}: {step.Result}, {pathfinder.PathfindingStatus}");
    if (!manager.HasLineOfSight(zone, cursor, next, manager.DefaultFilters))
        throw new InvalidOperationException("Pathfinder emitted a rejected movement segment.");
    cursor = next;
}
if (Vector3.Distance(cursor, end) > 2) throw new InvalidOperationException("Pathfinder did not consume the complete breach route.");
npc.movementComponent.FixedSpeed = true;
npc.movementComponent.MaxSpeedBase = 200;
npc.movementComponent.ForceUpdatePosition();
typeof(NpcMovementComponent).GetMethod("PathToInternal", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
    .Invoke(npc.movementComponent, [end, (short)100]);
if (!npc.movementComponent.IsMoving || !npc.movementComponent.IsDestinationValid || npc.movementComponent.ShouldForceFlyingFlag ||
    !manager.HasLineOfSight(zone, new(npc.X, npc.Y, npc.Z), npc.movementComponent.Destination, manager.DefaultFilters))
    throw new InvalidOperationException("NpcMovementComponent did not accept a walkable breach segment.");
Console.WriteLine($"PASS: NpcMovementComponent accepted destination={npc.movementComponent.Destination}, velocity={npc.movementComponent.Velocity}");
revision = manager.GetNavigationRevision(zone);
wall.Health = 100;
Vector3? floor = manager.GetFloorBeneath(zone, position, 4096, manager.DefaultFilters);
if (!floor.HasValue || Math.Abs(floor.Value.Z - 4419.2f) > 0.1 || manager.GetNavigationRevision(zone) <= revision ||
    manager.HasLineOfSight(zone, start, end, manager.DefaultFilters))
    throw new InvalidOperationException("Repair did not restore ledge, blocking, and revision.");
Console.WriteLine($"PASS: component health transitions, server provider, cached Pathfinder replot and node consumption. Repaired floor={floor}");
var postern = new ProbeWall { Keep = keep, ID = 10, Skin = 13, X = door.X, Y = door.Y, Z = door.Z, CurrentRegion = region };
postern.Health = 100;
manager.RegisterKeepWall(postern);
postern.Health = 0;
postern.Health = 100;
Vector3 doorPosition = new(door.X, door.Y, door.Z);
var blocked = manager.GetClosestPoint(zone, doorPosition, 1, 1, 20, manager.BlockingDoorAvoidanceFilters);
door.State = eDoorState.Open;
var opened = manager.GetClosestPoint(zone, doorPosition, 1, 1, 20, manager.BlockingDoorAvoidanceFilters);
if (blocked.HasValue || !opened.HasValue) throw new InvalidOperationException($"Postern door claims were not restored: blocked={blocked}, opened={opened}");
Console.WriteLine("PASS: real registered postern-door claims survive destruction/repair of their wall tile and still open/close.");
manager.Stop();
DOL.Logging.LoggerManager.Stop();
return 0;

sealed class ProbeWall : GameKeepComponent
{
    public override int MaxHealth => 100;
}

sealed class ProbeNpc : GameNPC
{
    public override int MaxHealth => 100;
}

sealed class ProbeDoor : GameDoorBase
{
    public override int MaxHealth => 100;
}
