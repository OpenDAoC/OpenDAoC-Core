using System;
using System.IO;
using System.Reflection;
using DOL.GS;
using Kiki;

public class ClientLosCityParitySeed : Seed
{
    private const string Key = "server-los-city-parity-run";
    public override void Run(SeedContext s)
    {
        s.Character("Wizard", 50).At(new Location(50, 32366, 21177, 8071)).PrivLevel(3).AutoSpec().GeneratedGear();
        s.Log("Independent city observer at verified north arrival. Existing parity runs remain active.");
    }

    public override void Actions(SeedActions a)
    {
        a.Add("Observer status", p => "state=" + p.Client.ClientState + "; region=" + p.CurrentRegionID + "; position=" + p.X + "," + p.Y + "," + p.Z);
        a.Add("Enable observer debug flight", p =>
        {
            p.TempProperties.SetProperty(GamePlayer.DEBUG_MODE_PROPERTY, true);
            p.Out.SendDebugMode(true);
            return "Observer debug flight enabled; NPC endpoint coordinates and client LoS request remain unchanged";
        });
        a.Add("Run revised city comparisons", p =>
        {
            var previous = p.TempProperties.GetProperty<ClientLosParityRun>(Key, null);
            if (previous != null) return previous.Status;
            string directory = Path.Combine(AppContext.BaseDirectory, "collision");
            string output = Path.Combine(directory, "parity-city-results-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".csv");
            var constructor = typeof(ClientLosParityRun).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(GamePlayer), typeof(string), typeof(string), typeof(int) }, null);
            if (constructor == null) throw new SeedException("Diagnostic constructor unavailable");
            var run = (ClientLosParityRun) constructor.Invoke(new object[] { p, Path.Combine(directory, "parity-city-revised.csv"), output, 1000 });
            p.TempProperties.SetProperty(Key, run);
            return run.Status + "; output=" + output;
        });
        a.Add("City run status", p => p.TempProperties.GetProperty<ClientLosParityRun>(Key, null)?.Status ?? "No city run started");
        a.Add("Replay city 76 for native snapshot", p =>
        {
            string directory = Path.Combine(AppContext.BaseDirectory, "collision");
            string[] rows = File.ReadAllLines(Path.Combine(directory, "parity-city-revised.csv"));
            string sample = Path.Combine(directory, "parity-city-replay76.csv");
            File.WriteAllLines(sample, new[] { rows[0], rows[76] });
            string output = Path.Combine(directory, "parity-city-replay76-results-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".csv");
            var constructor = typeof(ClientLosParityRun).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(GamePlayer), typeof(string), typeof(string), typeof(int) }, null);
            var run = (ClientLosParityRun) constructor.Invoke(new object[] { p, sample, output, 30000 });
            p.TempProperties.SetProperty(Key, run);
            return run.Status + "; output=" + output;
        });
        a.Add("Pause city timer and inspect endpoints", p =>
        {
            var run = p.TempProperties.GetProperty<ClientLosParityRun>(Key, null);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var timer = (ECSGameTimer) typeof(ClientLosParityRun).GetField("_timer", flags).GetValue(run);
            timer.Stop();
            var source = (GameNPC) typeof(ClientLosParityRun).GetField("_source", flags).GetValue(run);
            var target = (GameNPC) typeof(ClientLosParityRun).GetField("_target", flags).GetValue(run);
            return "paused; source=" + source.ObjectID + ":" + source.X + "," + source.Y + "," + source.Z +
                "; target=" + target.ObjectID + ":" + target.X + "," + target.Y + "," + target.Z +
                "; sourceFlags=" + source.Flags + "; targetFlags=" + target.Flags +
                "; observer=" + p.X + "," + p.Y + "," + p.Z;
        });
        a.Add("Replay outdoor single snapshot fixture", p =>
        {
            string directory = Path.Combine(AppContext.BaseDirectory, "collision");
            string output = Path.Combine(directory, "parity-outdoor-single-results-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".csv");
            var constructor = typeof(ClientLosParityRun).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(GamePlayer), typeof(string), typeof(string), typeof(int) }, null);
            var run = (ClientLosParityRun) constructor.Invoke(new object[] { p, Path.Combine(directory, "parity-outdoor-single.csv"), output, 30000 });
            p.TempProperties.SetProperty(Key, run);
            return run.Status + "; output=" + output;
        });
        a.Add("Resume city timer", p =>
        {
            var run = p.TempProperties.GetProperty<ClientLosParityRun>(Key, null);
            var timer = (ECSGameTimer) typeof(ClientLosParityRun).GetField("_timer", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(run);
            timer.Start(100);
            return "City diagnostic timer resumed";
        });
        a.Add("Run supplemental city comparisons", p =>
        {
            string directory = Path.Combine(AppContext.BaseDirectory, "collision");
            string output = Path.Combine(directory, "parity-city-supplemental-results-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".csv");
            var constructor = typeof(ClientLosParityRun).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(GamePlayer), typeof(string), typeof(string), typeof(int) }, null);
            var run = (ClientLosParityRun) constructor.Invoke(new object[] { p, Path.Combine(directory, "parity-city-supplemental.csv"), output, 1000 });
            p.TempProperties.SetProperty(Key, run);
            return run.Status + "; output=" + output;
        });
        a.Add("Run selected primary supplements", p =>
        {
            string directory = Path.Combine(AppContext.BaseDirectory, "collision");
            string output = Path.Combine(directory, "parity-primary-supplement-results-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".csv");
            var constructor = typeof(ClientLosParityRun).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(GamePlayer), typeof(string), typeof(string), typeof(int) }, null);
            var run = (ClientLosParityRun) constructor.Invoke(new object[] { p, Path.Combine(directory, "parity-primary-selected.csv"), output, 1000 });
            p.TempProperties.SetProperty(Key, run);
            return run.Status + "; output=" + output;
        });
        a.Add("Stop city run", p =>
        {
            var run = p.TempProperties.GetProperty<ClientLosParityRun>(Key, null);
            if (run == null) return "No city run started";
            typeof(ClientLosParityRun).GetMethod("Finish", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(run, new object[] { "Stopped by city operator" });
            return run.Status;
        });
    }
}
