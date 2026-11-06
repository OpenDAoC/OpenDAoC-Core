// kiki-seed: Gotar server LoS coverage
// env: gotar-los
// description: Check authoritative coverage near the verified Fort Atla bind stone.
using DOL.AI.Brain;
using DOL.GS;
using Kiki;

public sealed class GotarCoverage : Seed
{
    public override void Run(SeedContext s)
    {
        // Production-verified Fort Atla Bind Stone: region240 (749245,815736,4533).
        var at = new Location(240, 749405, 815736, 4533);
        var target = s.Spawn(at.Offset(200, 0), n =>
        {
            n.Name = "Gotar LoS target"; n.Model = 920; n.Size = 50; n.Level = 20;
            n.Flags = GameNPC.eFlags.FLYING; n.SetOwnBrain(new BlankBrain());
        });
        s.Character("Skald", 20).At(at).PrivLevel(3).AutoSpec().GeneratedGear().OnLogin(p =>
        {
            p.StartInvulnerabilityTimer(3600000, null); p.TargetObject = target;
            bool covered = p.CurrentZone != null && p.CurrentZone.ID == 103 && ServerLineOfSight.HasZoneGeometry(p.CurrentZone);
            p.Say("Gotar server collision assets loaded=" + covered + ". Use /serverlos on the selected target, then explore nearby obstacles. Collision assets must be installed before starting this environment.");
        });
    }
}
