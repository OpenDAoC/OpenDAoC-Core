using System.Numerics;
using DOL.AI.Brain;
using DOL.GS;
using Kiki;

public sealed class OldThidrankiWallRegression : Seed
{
    public override void Run(SeedContext s)
    {
        var keep = GameServer.KeepManager.GetKeepByID(129);
        if (keep?.CurrentRegion == null) throw new SeedException("Old Thidranki / Thidranki Faste must be loaded.");
        bool clear = ServerLineOfSight.HasLineOfSight(keep.CurrentRegion,
            new Vector3(549470, 621209, 4532), new Vector3(551059, 618995, 4469));
        s.Log("Old Thidranki retained screenshot ray clear=" + clear + " (must be false).");
        if (clear) throw new SeedException("Install the CSV-sector corrected zone299 assets before running this seed.");
        var destination = new Location(OldThidranki.RegionId, 551059, 618995, 4405);
        var npc = s.Spawn(destination, n =>
        {
            n.Name = "Old Thidranki wall target"; n.Model = 920; n.Size = 50; n.Level = 35;
            n.Flags = GameNPC.eFlags.FLYING; n.SetOwnBrain(new BlankBrain());
        });
        s.Character("Sorcerer", 35, race: "Briton").At(new Location(OldThidranki.RegionId, 549470, 621209, 4468).Facing(destination))
            .PrivLevel(3).AutoSpec().GeneratedGear().OnLogin(p =>
            {
                p.StartInvulnerabilityTimer(3600000, null); p.TargetObject = npc;
                p.Say("Old Thidranki wall regression: let the keep load, then /serverlos and targeted spells must be blocked. This uses corrected CSV sector scale settings with DAT terrain images.");
            });
    }
}
