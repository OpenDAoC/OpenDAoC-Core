using System;
using System.Numerics;
using DOL.AI.Brain;
using DOL.GS;
using Kiki;

// Retains the user's verified rampart position and the piper fairy's spawn position.
public sealed class BenowycWallRegression : Seed
{
    public override void Run(SeedContext s)
    {
        var keep = GameServer.KeepManager.GetKeepByID(50);
        if (keep == null || keep.Height != 2) throw new SeedException("This regression requires Benowyc at height tier 2; the seed does not change keep state.");
        var region = keep.CurrentRegion;
        Vector3 source = new(652150, 346402, 5346), target = new(651329, 346416, 4731);
        bool screenshot = ServerLineOfSight.HasLineOfSight(region, source, target);
        bool exterior = ServerLineOfSight.HasLineOfSight(region, new Vector3(651329, 346416, 4760), new Vector3(651345, 346416, 4760));
        s.Log("Loaded zones=" + ServerLineOfSight.LoadedZoneCount + "; screenshot ray clear=" + screenshot + "; exterior control clear=" + exterior);
        if (screenshot || !exterior) throw new SeedException("Corrected collision failed the retained wall/control checks.");
        var targetLocation = new Location(239, 651329, 346416, 4696);
        var targetNpc = s.Spawn(targetLocation, n =>
        {
            n.Name = "Wall regression target"; n.Model = 603; n.Size = 55; n.Level = 50;
            n.Flags = GameNPC.eFlags.FLYING;
            n.SetOwnBrain(new BlankBrain());
        });
        s.Character("Wizard", 50).At(new Location(239, 652150, 346402, 5282).Facing(targetLocation))
            .PrivLevel(3).AutoSpec().GeneratedGear().OnLogin(p =>
            {
                p.StartInvulnerabilityTimer(3600000, null);
                p.TargetObject = targetNpc;
                p.Say("Retained Benowyc wall regression: /serverlos and targeted spells should be blocked from this rampart position while the wall is intact at height tier 2.");
            });
    }
}
