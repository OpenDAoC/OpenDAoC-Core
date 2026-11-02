using System;
using DOL.GS;
using DOL.AI.Brain;
using Kiki;

// Original completed mismatch: keep55/index1, serverFalse/clientTrue, 2026-11-02.
// This seed does not change keep state. Surface support is not certified reachability.
public sealed class HurburyParity001 : Seed
{
    private const string Key = "hurbury-parity-001:";
    public override void Run(SeedContext s)
    {
        var keep = GameServer.KeepManager.GetKeepByID(55);
        if (keep == null || keep.Height != 2) throw new SeedException("Requires Hurbury at height2; no keep state is changed.");
        var source = s.Spawn(new Location(239, 546362, 335916, 4410), n => Configure(n, "Hurbury 001 source"));
        var target = s.Spawn(new Location(239, 546991, 337288, 3903), n => Configure(n, "Hurbury 001 target"));
        s.Log("Original pair: source546362,335916,4410; target546991,337288,3903; model920/size50, native eye60.");
        s.Log("Current server LoS=" + ServerLineOfSight.HasLineOfSight(source, target));
        s.Character("Wizard", 50).At(new Location(239, 547656, 337253, 3810)).PrivLevel(3).AutoSpec().GeneratedGear().OnLogin(p =>
        {
            p.TempProperties.SetProperty(Key + "source", source);
            p.TempProperties.SetProperty(Key + "target", target);
            p.StartInvulnerabilityTimer(3600000, null); p.TargetObject = target;
            p.Say("Hurbury parity001: remain at the observer while the entire keep loads. Compare requests a fresh source/target proxy ray after30seconds. Original serverFalse/clientTrue is preserved separately.");
        });
    }
    private static void Configure(GameNPC n, string name)
    {
        n.Name = name; n.Model = 920; n.Size = 50; n.Level = 50;
        n.Flags = GameNPC.eFlags.PEACE | GameNPC.eFlags.FLYING;
        n.SetOwnBrain(new BlankBrain());
    }
    public override void Actions(SeedActions a)
    {
        a.Add("Compare after30seconds", p =>
        {
            if (p.TempProperties.GetProperty<bool>(Key + "used", false)) return "This proxy pair was already requested; use a fresh seed for another comparison.";
            var source = p.TempProperties.GetProperty<GameNPC>(Key + "source", null) ?? throw new SeedException("Use Seed & play first.");
            var target = p.TempProperties.GetProperty<GameNPC>(Key + "target", null) ?? throw new SeedException("Use Seed & play first.");
            var session = ClientLosProbe.Begin(p); bool sent = false;
            p.TempProperties.SetProperty(Key + "used", true);
            p.TempProperties.SetProperty(Key + "result", "Waiting30seconds for keep geometry and proxy visibility...");
            new ECSGameTimer(p, timer =>
            {
                try
                {
                    if (!sent) { session.Request(source, target); sent = true; return 100; }
                    var result = session.Poll(); if (result == null) return 100;
                    string text = "Hurbury001 server=" + result.ServerHasLineOfSight + "; client=" + result.ClientHasLineOfSight + "; status=" + result.Status + "; sourceID=" + source.ObjectID + "; targetID=" + target.ObjectID;
                    p.TempProperties.SetProperty(Key + "result", text); p.Say(text);
                }
                catch (Exception error) { p.TempProperties.SetProperty(Key + "result", error.Message); }
                session.Dispose(); return 0;
            }, 30000);
            return "Scheduled30second settled proxy comparison. Remain near the observer point.";
        });
        a.Add("Last comparison", p => p.TempProperties.GetProperty<string>(Key + "result", "No comparison requested."));
        a.Add("Return to observer", p => { p.TeleportTo(new Location(239, 547656, 337253, 3810)); return "At validated exterior observer point."; });
    }
}
