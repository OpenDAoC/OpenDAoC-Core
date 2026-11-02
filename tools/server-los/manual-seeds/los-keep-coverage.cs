using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using DOL.GS;
using Kiki;

// Administrative audit only: reads live objects; never changes a keep or door.
public sealed class KeepLosCoverageSeed : Seed
{
    public override void Run(SeedContext s)
    {
        var zones = new Dictionary<Zone, int>();
        int active = 0, noZone = 0, ignoredSlots = 0;
        foreach (var keep in GameServer.KeepManager.GetAllKeeps())
        {
            foreach (var component in keep.KeepComponents)
            {
                if (component.ObjectState != GameObject.eObjectState.Active) continue;
                if ((uint)component.ID >= 32) { ignoredSlots++; continue; }
                active++;
                var zone = component.CurrentZone;
                if (zone == null) { noZone++; continue; }
                zones.TryGetValue(zone, out int count);
                zones[zone] = count + 1;
            }
        }
        s.Log("Active client-visible keep components=" + active + "; ignored slots=" + ignoredSlots + "; no zone=" + noZone + "; zones=" + zones.Count);
        foreach (var pair in zones)
            s.Log("Zone " + pair.Key.ID + ": components=" + pair.Value + "; unsupported=" + ServerLosDynamicCoverage.IsUnsupported(pair.Key));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var snapshot = typeof(ServerLosDynamicCoverage).GetField("_snapshot", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).GetValue(null);
        var registered = (System.Collections.IDictionary)snapshot.GetType().GetProperty("Zones").GetValue(snapshot);
        foreach (System.Collections.DictionaryEntry pair in registered)
        {
            var zone = (Zone)pair.Key;
            if (!ServerLosDynamicCoverage.IsUnsupported(zone)) continue;
            int failures = 0;
            foreach (var entry in (Array)pair.Value)
            {
                var t = entry.GetType();
                if ((bool)t.GetField("_valid", flags).GetValue(entry)) continue;
                var component = (DOL.GS.Keeps.GameKeepComponent)t.GetField("Component", flags | System.Reflection.BindingFlags.Public).GetValue(entry);
                if (failures++ < 3) s.Log("Invalid placement zone=" + zone.ID + "; keep=" + component.Keep.Name + "; center=" + component.Keep.X + "," + component.Keep.Y + "; grid=" + component.ComponentX + "," + component.ComponentY + "; heading=" + component.ComponentHeading);
            }
            s.Log("Zone " + zone.ID + " invalid placement count=" + failures);
        }

        var benowyc = GameServer.KeepManager.GetKeepByID(50);
        if (benowyc == null || benowyc.CurrentRegion == null) throw new SeedException("Benowyc is not loaded.");
        var source = new Vector3(651329, 346416, 4760); // Verified piper fairy spawn plus 64 eye units.
        var target = source + new Vector3(16, 0, 0);
        bool clear = ServerLineOfSight.HasLineOfSight(benowyc.CurrentRegion, source, target);
        s.Log("Zone 15 short exterior control clear=" + clear);
        if (!clear) throw new SeedException("Zone 15 remains blocked at the exterior control.");
        for (int i = 0; i < 100; i++) ServerLineOfSight.HasLineOfSight(benowyc.CurrentRegion, source, target);
        var timer = new Stopwatch();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        timer.Start();
        int visible = 0;
        for (int i = 0; i < 10000; i++)
            if (ServerLineOfSight.HasLineOfSight(benowyc.CurrentRegion, source, target)) visible++;
        timer.Stop();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        s.Log("Zone 15 repeated exterior rays: visible=" + visible + "; mean microseconds=" + (timer.Elapsed.TotalMilliseconds * 1000 / 10000) + "; allocated bytes=" + bytes);
        s.Character("Wizard", 50).At(new Location(239, 651329, 346416, 4706)).PrivLevel(3).AutoSpec().GeneratedGear();
    }
}
