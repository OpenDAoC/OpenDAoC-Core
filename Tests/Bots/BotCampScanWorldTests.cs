using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void CampScanKeepsNativeEligibilityWithIndexedZones()
    {
        Region region = EnsureWorld();
        GamePlayer viewer = TestWorld.CreatePlayer(region, 30000, 40000);
        var addedZones = new List<Zone>();
        var npcs = new List<GameNPC>();
        try
        {
            // Extra zones force the same indexed path used by the home regions.
            for (int i = 0; i < 4; i++)
            {
                var zone = new Zone(region, (ushort)(60000 + i), "distant scan zone", 100000 + i * 65536, 0,
                    65536, 65536, 0, false, 0, false, 0, 0, 0, 0, 0, true);
                region.Zones.Add(zone);
                addedZones.Add(zone);
            }
            npcs.Add(AddMob(region, "eligible prey", 10, 31000, 40000));
            npcs.Add(AddMob(region, "peaceful prey", 10, 31200, 40000));
            npcs[^1].Flags |= GameNPC.eFlags.PEACE;
            npcs.Add(AddMob(region, "untargetable prey", 10, 31400, 40000));
            npcs[^1].Flags |= GameNPC.eFlags.CANTTARGET;
            npcs.Add(AddMob(region, "realm guard", 10, 31600, 40000));
            npcs[^1].Realm = eRealm.Midgard;
            foreach (GameNPC service in new GameNPC[] { new GameMerchant(), new GameTrainer(), new GameTeleporter(), new GameTrainingDummy() })
            {
                service.Name = "excluded service " + service.GetType().Name;
                service.Level = 10;
                service.Realm = eRealm.None;
                TestWorld.AddNpc(service, region, 32000, 40000);
                service.Health = service.MaxHealth;
                npcs.Add(service);
            }
            HuntingSpots.ClearCaches();
            var scan = HuntingSpots.Scan(region, viewer);
            Assert.Contains(scan, mob => mob.Name == "eligible prey");
            foreach (GameNPC excluded in npcs.Skip(1)) Assert.DoesNotContain(scan, mob => mob.Name == excluded.Name);
            // Native hostility rules still decide which otherwise eligible monsters can be attacked.
            Assert.All(scan, mob => Assert.True(GameServer.ServerRules.IsAllowedToAttack(viewer,
                npcs.Single(npc => npc.Name == mob.Name), true)));
        }
        finally
        {
            foreach (GameNPC npc in npcs) npc.Delete();
            foreach (Zone zone in addedZones) { region.Zones.Remove(zone); zone.Delete(); }
            TestWorld.RemovePlayer(viewer);
            HuntingSpots.ClearCaches();
        }
    }
}
