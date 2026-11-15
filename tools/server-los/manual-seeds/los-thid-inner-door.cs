// kiki-seed: Old Thidranki inner door LoS
// env: los-target-door
// description: The selected inner door is visible; its closed panel still blocks other targets.
using System.Numerics;
using DOL.GS;
using Kiki;

public sealed class ThidInnerDoorRegression : Seed
{
    private const int DoorId = 299041402;
    public override void Run(SeedContext s)
    {
        ServerLineOfSight.LoadDirectory(System.IO.Path.Combine(System.AppContext.BaseDirectory, "collision"));
        GameDoorBase door = DoorMgr.GetDoorByID(DoorId);
        if (door == null || door.CurrentRegionID != OldThidranki.RegionId || door.State != eDoorState.Closed)
            throw new SeedException("Requires the existing closed Old Thidranki inner door 299041402. The seed does not change door state.");
        var observer = new GameNPC { CurrentRegion = door.CurrentRegion, X = 549205, Y = 620400, Z = 4445, ObjectState = GameObject.eObjectState.Active };
        var behind = new GameNPC { CurrentRegion = door.CurrentRegion, X = door.X, Y = door.Y, Z = door.Z, ObjectState = GameObject.eObjectState.Active };
        bool own = ServerLineOfSight.HasLineOfSight(observer, door);
        bool other = ServerLineOfSight.HasLineOfSight(observer, behind);
        bool raw = ServerLineOfSight.HasLineOfSight(door.CurrentRegion, new Vector3(observer.X, observer.Y, observer.Z + 64), new Vector3(door.X, door.Y, door.Z + 64));
        s.Log("Selected door clear=" + own + "; target behind door clear=" + other + "; raw ray clear=" + raw);
        if (!own || other || raw) throw new SeedException("Inner door visibility regression failed.");
        var target = new Location(OldThidranki.RegionId, door.X, door.Y, door.Z);
        s.Character("Sorcerer", 35, race: "Briton").At(new Location(OldThidranki.RegionId, observer.X, observer.Y, observer.Z).Facing(target))
            .PrivLevel(3).AutoSpec().GeneratedGear().OnLogin(p =>
            {
                p.StartInvulnerabilityTimer(3600000, null); p.TargetObject = door;
                p.Say("Old Thidranki inner door: /serverlos must report CLEAR for this door. The closed door must still block targets behind it.");
            });
    }
}
