
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
	//As of 2nd August 2025, this is used to store every GameNPC in the game, and then save their updated LastKillTime to the database if dirty
	public static class NpcMgr
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        static readonly List<GameNPC> m_frontiersNPCs = new();
        static readonly List<GameNPC> m_npcs = new();

		static ConcurrentDictionary<ushort, List<GameNPC>> zoneXNPCs = new ConcurrentDictionary<ushort, List<GameNPC>>();

		public static void AddNPC(GameNPC npc)
		{
			m_npcs.Add(npc);
			if (npc.CurrentZone != null)
			{
				//log.Info($"Add NPC {npc.Name} to {npc.CurrentZone.Description}");
				if (!zoneXNPCs.ContainsKey(npc.CurrentZone.ID))
				{
					zoneXNPCs.TryAdd(npc.CurrentZone.ID, new List<GameNPC>());
				}
				zoneXNPCs[npc.CurrentZone.ID].Add(npc);

				if (npc.CurrentZone.IsRvR && npc.CurrentRegionID != 238 && npc.CurrentRegionID != 249)
				{
					m_frontiersNPCs.Add(npc);
				}
			}
        }

		public static void RemoveNPC(GameNPC npc)
		{
			m_npcs.Remove(npc);
			if (zoneXNPCs.ContainsKey(npc.CurrentZone.ID))
			{
				zoneXNPCs[npc.CurrentZone.ID].Remove(npc);
			}
        }

		public static List<GameNPC> GetNPCs() => m_npcs;
        public static List<GameNPC> GetFrontiersNPCs() => m_frontiersNPCs;
        public static List<GameNPC> GetNPCOfZoneID(ushort zoneId) => zoneXNPCs.ContainsKey(zoneId) ? zoneXNPCs[zoneId] : new List<GameNPC>();

        // Dirty is currently only set for LastKillTime, NOTHING else - 2nd August 2025
        public static int SaveNPCs()
		{
			return 0;
			/*
			log.Info($"NpcMgr.SaveNPCs... {m_npcs.Count}");

            int dirtyNPCs = 0;
			foreach (GameNPC npc in m_npcs)
			{
				if (npc != null && npc.Dirty)
                {
					log.Info($"npc is dirty, saving");
                    npc.SaveBlackthornRelatedInfo();

					log.Info($"npc saved");
                    dirtyNPCs += 1;
				}
            }
            log.Info($"NpcMgr.SaveNPCs finished {dirtyNPCs} dirty npcs...");
            return dirtyNPCs;*/
        }


    }
}
