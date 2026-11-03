// kiki-seed: Server LoS readiness
// env: server-los-3d
// description: Reports collision coverage and checks that client flags cannot change server visibility.
using System;
using DOL.GS;
using Kiki;

public class ServerLosSmokeSeed : Seed
{
    public override void Run(SeedContext s)
    {
        s.Log("Loaded server LoS zones: " + ServerLineOfSight.LoadedZoneCount);
        if (ServerLineOfSight.LoadedZoneCount == 0)
            s.Log("BLOCKED: no collision assets installed. Non-self visibility is expected to be denied; world parity is unverified.");
        // Verified in the world DB: West Downs, region 239, zone 1 (Salisbury Plains).
        var spot = Location.Area("West Downs");
        var region = WorldMgr.GetRegion(spot.Region);
        var point = new System.Numerics.Vector3(spot.X, spot.Y, spot.Z + 64);
        bool covered = ServerLineOfSight.HasLineOfSight(region, point, point);
        s.Log("West Downs coverage=" + covered);
        if (covered)
        {
            var above = new System.Numerics.Vector3(spot.X, spot.Y, spot.Z + 50000);
            var across = new System.Numerics.Vector3(spot.X + 300, spot.Y, spot.Z + 50000);
            if (!ServerLineOfSight.HasLineOfSight(region, above, across))
                throw new SeedException("Expected an unobstructed ray well above West Downs terrain.");
            var top = new System.Numerics.Vector3(spot.X, spot.Y, spot.Z + 512);
            var bottom = new System.Numerics.Vector3(spot.X, spot.Y, spot.Z - 512);
            if (ServerLineOfSight.HasLineOfSight(region, top, bottom))
                throw new SeedException("Expected West Downs terrain to block a vertical ray spanning its verified ground elevation.");
            s.Log("PASS: real-zone overhead ray clear and vertical terrain ray blocked.");
        }
        var wizard = s.Character("Wizard", 50).At(spot).AutoSpec().GeneratedGear();
        var dummy = s.Spawn(spot.Offset(300, 0).Facing(spot), npc =>
        {
            npc.Name = "Server LoS Test Target";
            npc.Model = 920;
            npc.Level = 50;
            npc.Realm = eRealm.None;
        });
        wizard.OnLogin(p =>
        {
            p.TargetObject = dummy;
            p.Say("Server LoS target is ahead. Loaded zones: " + ServerLineOfSight.LoadedZoneCount +
                ". Missing geometry blocks sight; this seed does not certify client parity.");
        });
    }

    public override void Actions(SeedActions actions)
    {
        actions.Add("Check target visibility", p =>
            "Loaded zones=" + ServerLineOfSight.LoadedZoneCount + "; target LoS=" + p.TargetInView);
        actions.Add("Verify client flag is ignored", p =>
        {
            if (p.TargetObject == null)
                return "Select a target first.";
            bool before = p.TargetInView;
            p.TargetInView = !before;
            bool after = p.TargetInView;
            if (after != before)
                throw new SeedException("Visibility changed; repeat with stationary target and unchanged door state.");
            return "PASS: assigning the opposite client visibility flag did not change the server result (" + after + ").";
        });
    }
}
