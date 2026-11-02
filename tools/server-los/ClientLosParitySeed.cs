using System;
using System.IO;
using DOL.GS;
using Kiki;

public class ClientLosParitySeed : Seed
{
    public override void Run(SeedContext s)
    {
        s.Character("Wizard", 50).At(Location.Area("West Downs")).PrivLevel(3).AutoSpec().GeneratedGear();
        s.Log("Dedicated admin observer. Start comparisons with the seed action after logging in.");
    }

    public override void Actions(SeedActions a)
    {
        a.Add("Run 400 comparisons", p => Start(p, "parity-samples.csv", 3000));
        a.Add("Run pilot", p => Start(p, "parity-pilot.csv", 3000));
        a.Add("Status", p => ClientLosParityRun.CurrentStatus);
        a.Add("Enable observer flight", p =>
        {
            p.TempProperties.SetProperty(GamePlayer.DEBUG_MODE_PROPERTY, true);
            p.Out.SendDebugMode(true);
            return "Admin observer flight enabled to keep the camera at underwater and elevated samples; NPC endpoints unchanged.";
        });
        a.Add("Pause for endpoint inspection", p =>
        {
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var run = typeof(ClientLosParityRun).GetField("_active", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
            ((ECSGameTimer)typeof(ClientLosParityRun).GetField("_timer", flags).GetValue(run)).Stop();
            var source = (GameNPC)typeof(ClientLosParityRun).GetField("_source", flags).GetValue(run);
            var target = (GameNPC)typeof(ClientLosParityRun).GetField("_target", flags).GetValue(run);
            return $"source={source.ObjectID}({source.X},{source.Y},{source.Z}) target={target.ObjectID}({target.X},{target.Y},{target.Z}) sourceFlags={source.Flags} targetFlags={target.Flags}; {ClientLosParityRun.CurrentStatus}";
        });
        a.Add("Resume after endpoint inspection", p =>
        {
            var run = typeof(ClientLosParityRun).GetField("_active", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
            ((ECSGameTimer)typeof(ClientLosParityRun).GetField("_timer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(run)).Start(100);
            return ClientLosParityRun.CurrentStatus;
        });
        a.Add("Delegate city samples to independent client", p =>
        {
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var run = typeof(ClientLosParityRun).GetField("_active", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
            var field = typeof(ClientLosParityRun).GetField("_rows", flags);
            var rows = (string[])field.GetValue(run);
            var kept = new System.Collections.Generic.List<string>();
            foreach (var row in rows) if (!row.StartsWith("50,")) kept.Add(row);
            if ((int)typeof(ClientLosParityRun).GetField("_index", flags).GetValue(run) >= kept.Count)
                throw new SeedException("Primary run has already reached the city");
            field.SetValue(run, kept.ToArray());
            return "Primary run now covers100samples each in zones0,1,19; separate city client covers100revised samples inzone50.";
        });
        a.Add("Stop", p => { ClientLosParityRun.Stop(); return ClientLosParityRun.CurrentStatus; });
        a.Add("Pause background bot restoration", p =>
        {
            var field = typeof(DOL.GS.Bots.AutoBotManager).GetField("_nextRestore", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            if (field == null) throw new SeedException("Bot restore scheduling field not found");
            field.SetValue(null, long.MaxValue);
            return "Paused automatic bot restoration in this process only; saved bot rows unchanged. Restart restores normal scheduling.";
        });
        a.Add("Use one second settling after readiness", p =>
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var run = typeof(ClientLosParityRun).GetField("_active", flags).GetValue(null);
            if (run == null) throw new SeedException("No diagnostic run exists");
            typeof(ClientLosParityRun).GetField("_settleMs", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(run, 1000);
            return "Diagnostic waits one second before readiness checking and a further second after explicit proxy creates. Every row records its setting.";
        });
    }

    private static string Start(GamePlayer player, string name, int settleMs)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "collision");
        string result = Path.Combine(directory, "parity-results-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".csv");
        return ClientLosParityRun.Start(player, Path.Combine(directory, name), result, settleMs) + "; output=" + result;
    }
}
