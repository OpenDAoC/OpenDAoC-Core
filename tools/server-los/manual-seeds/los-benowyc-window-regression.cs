using System;
using System.Numerics;
using DOL.AI.Brain;
using DOL.GS;
using Kiki;

public sealed class BenowycWindowRegression : Seed
{
    private const string Key = "benowyc-window-regression";
    public override void Run(SeedContext s)
    {
        var keep = GameServer.KeepManager.GetKeepByID(50);
        if (keep == null || keep.Height != 2) throw new SeedException("Requires Benowyc at height tier 2; no keep state is changed.");
        var at = new Location(239, 652112, 346386, 5027);
        var target = s.Spawn(at, n =>
        {
            n.Name = "Window fairy target"; n.Model = 603; n.Size = 55; n.Level = 50;
            n.Flags = GameNPC.eFlags.FLYING;
            n.SetOwnBrain(new BlankBrain());
        });
        // Model zero has the same 64-unit fallback eye as the current player policy.
        var source = new GameNPC { Model = 0, Size = 50, X = 651779, Y = 346469, Z = 4696,
            CurrentRegion = keep.CurrentRegion, ObjectState = GameObject.eObjectState.Active, Flags = GameNPC.eFlags.FLYING };
        bool window = ServerLineOfSight.HasLineOfSight(source, target);
        bool wall = ServerLineOfSight.HasLineOfSight(keep.CurrentRegion, new Vector3(652150, 346402, 5346), new Vector3(651329, 346416, 4786));
        s.Log("Retained window NPC endpoint clear=" + window + "; retained solid-wall ray clear=" + wall);
        if (!window || wall) throw new SeedException("Window/wall regression failed.");
        s.Character("Wizard", 50).At(new Location(239, 651779, 346469, 4696).Facing(at))
            .PrivLevel(3).AutoSpec().GeneratedGear().OnLogin(p =>
            {
                p.TempProperties.SetProperty(Key + "target", target);
                p.StartInvulnerabilityTimer(3600000, null); p.TargetObject = target;
                p.Say("Benowyc window regression: /serverlos and targeted spells should see the fairy through the window. Let the scene load before using Compare with client; stand still during the comparison.");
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
                    string text = "Window: server=" + result.ServerHasLineOfSight + "; client=" + result.ClientHasLineOfSight + "; status=" + result.Status;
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
