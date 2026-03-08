using DOL.GS.Quests;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class RoamingQuestManager : GameServiceBase
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static RoamingQuestManager _instance;
        public static RoamingQuestManager Instance => _instance ??= new RoamingQuestManager();

        private const int NPCS_PER_ZONE = 2; // 2-3 per zone
        private long _lastCheck;

        private RoamingQuestManager()
        {
            _lastCheck = GameLoop.GameLoopTime;
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            log.Info("RoamingQuestManager initialized");
           // Instance.InitialSpawn();
            
            // Register for quest acceptance event
           // GameEventMgr.AddHandler(GamePlayerEvent.AcceptQuest, OnQuestAccepted);
        }

        private static void OnQuestAccepted(DOLEvent e, object sender, EventArgs args)
        {
            if (args is QuestEventArgs qargs && qargs.Source is RoamingQuestNPC npc)
            {
                var quest = GameObject.DataQuestCache.FirstOrDefault(a => a.ID == qargs.QuestID);
                if (quest != null && quest is DQRewardQ dq)
                {
                    npc.OnQuestAccepted(qargs.Player, dq);
                }
            }
        }

        public override void Tick()
        { 
            // Check population every 5 minutes
            if (GameLoop.GameLoopTime - _lastCheck > 3000)
            {
                log.Info($"check pop");
                CheckPopulation();
                _lastCheck = GameLoop.GameLoopTime;
            }
        }

        private void InitialSpawn()
        {
            CheckPopulation();
        }

        private void CheckPopulation()
        {
            foreach (var zone in WorldMgr.Zones.Values)
            {
                if (zone.IsDungeon || zone.IsRvR || zone.ID == 0 || !zone.InGame) continue;

                if (zone.ID != 200) continue;

                var roamingNPCs = NpcMgr.GetNPCOfZoneID(zone.ID).OfType<RoamingQuestNPC>().ToList();
                Console.WriteLine($"Got {roamingNPCs.Count} roaming");
                foreach (GameNPC npc in roamingNPCs)
                {
                    Console.WriteLine($"Npc {npc.Name}");
                }
                if (roamingNPCs.Count < NPCS_PER_ZONE)
                {
                    int needed = NPCS_PER_ZONE - roamingNPCs.Count;
                    for (int i = 0; i < needed; i++)
                    {
                        SpawnNPCInZone(zone);
                    }
                }
            }
        }

        public void OnNPCRemoved(ushort zoneId)
        {
            Zone zone = WorldMgr.GetZone(zoneId);
            if (zone != null)
            {
                SpawnNPCInZone(zone);
            }
        }

        private async void SpawnNPCInZone(Zone zone)
        {
            // Pick random location in zone 
            int x = zone.XOffset + Util.Random(0, 50000);
            int y = zone.YOffset + Util.Random(0, 50000);
            int z = 5000;// fix this zone.GetGroundZ(x, y);

            RoamingQuestNPC npc = new RoamingQuestNPC();
            npc.Name = "Roaming Adventurer " + System.Guid.NewGuid().ToString().Substring(1, 6);
            npc.Model = 10; // Randomize later
            npc.Level = 10; // Adjust based on zone level
            npc.Realm = eRealm.None;
            npc.CurrentRegionID = (ushort)zone.ZoneRegion.ID;
            npc.X = x;
            npc.Y = y;
            npc.Z = z;
            npc.RoamingRange = 2000;
            npc.SetOwnBrain(new RoamingQuestBrain());
            npc.AddToWorld();

            log.Info($"Spawned RoamingQuestNPC {npc.Name} in {zone.Description} at {x}, {y}");

            // Generate quest for this NPC
            await QuestGen_Roaming.Instance.GenerateQuestForNPC(npc);
        }
    }
}
