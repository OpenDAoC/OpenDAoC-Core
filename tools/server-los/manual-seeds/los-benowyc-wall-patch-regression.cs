using System;
using System.Numerics;
using DOL.AI.Brain;
using DOL.GS;
using Kiki;

public sealed class BenowycWallPatchRegression : Seed
{
    private const string Key = "benowyc-wall-patch-regression";
    public override void Run(SeedContext s)
    {
        var keep = GameServer.KeepManager.GetKeepByID(50);
        if (keep == null || keep.Height != 2) throw new SeedException("Requires Benowyc at height tier 2; no keep state is changed.");
        var at = new Location(239, 652246, 344437, 4696);
        var target = s.Spawn(at, n =>
        {
            n.Name = "Merlon fairy target"; n.Model = 603; n.Size = 55; n.Level = 50;
            n.Flags = GameNPC.eFlags.FLYING;
            n.SetOwnBrain(new BlankBrain());
        });
        Vector3 targetEye = new(652246, 344437, 4786);
        bool patchBlocked = !ServerLineOfSight.HasLineOfSight(keep.CurrentRegion, new Vector3(652269.8125f, 344655.3125f, 5347.0654f), targetEye);
        bool rounded = ServerLineOfSight.HasLineOfSight(keep.CurrentRegion, new Vector3(652335, 344558, 5348), targetEye);
        bool precise = ServerLineOfSight.HasLineOfSight(keep.CurrentRegion, new Vector3(652335.4375f, 344558.71875f, 5348.3667f), targetEye);
        bool wall = ServerLineOfSight.HasLineOfSight(keep.CurrentRegion, new Vector3(652150, 346402, 5346), new Vector3(651329, 346416, 4786));
        s.Log("Patch blocks=" + patchBlocked + "; rounded ray clear=" + rounded + "; precise ray clear=" + precise + "; solid wall clear=" + wall);
        if (!patchBlocked || !precise || wall) throw new SeedException("Patched wall/precision regression failed.");
        s.Character("Sorcerer", 35, race: "Briton", gender: "female").At(new Location(239, 652269, 344655, 5283).Facing(at))
            .PrivLevel(3).AutoSpec().GeneratedGear().OnLogin(p =>
            {
                p.TempProperties.SetProperty(Key + "target", target);
                p.StartInvulnerabilityTimer(3600000, null); p.TargetObject = target;
                p.Say("Benowyc merlon regression: /serverlos and targeted spells must be blocked by the patched stone wall. Let the scene load before using Compare with client; stand still during the comparison.");
            });
    }

    public override void Actions(SeedActions a)
    {
        a.Add("Compare with client", p =>
        {
            if (p.TempProperties.GetProperty<bool>(Key + "used", false)) return "Use a fresh Seed & play to compare this pair again.";
            var target = p.TempProperties.GetProperty<GameNPC>(Key + "target", null) ?? throw new SeedException("Use Seed & play first.");
            var session = ClientLosProbe.Begin(p); bool sent = false;
            p.TempProperties.SetProperty(Key + "used", true);
            p.TempProperties.SetProperty(Key + "result", "Waiting for scene loading...");
            new ECSGameTimer(p, timer =>
            {
                try
                {
                    if (!sent) { session.Request(p, target); sent = true; return 100; }
                    var result = session.Poll(); if (result == null) return 100;
                    string text = "Merlon: server=" + result.ServerHasLineOfSight + "; client=" + result.ClientHasLineOfSight + "; status=" + result.Status;
                    p.TempProperties.SetProperty(Key + "result", text); p.Say(text);
                }
                catch (Exception e) { p.TempProperties.SetProperty(Key + "result", e.Message); }
                session.Dispose(); return 0;
            }, 3000);
            return "Comparison scheduled; read Last comparison after a few seconds.";
        });
        a.Add("Last comparison", p => p.TempProperties.GetProperty<string>(Key + "result", "No comparison yet."));
    }
}
