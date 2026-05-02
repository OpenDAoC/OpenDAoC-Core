
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
	//As of 2nd August 2025, this is used to store every GameNPC in the game, and then save their updated LastKillTime to the database if dirty
	public static class NpcMgr
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        static readonly object m_sync = new();
        static readonly List<GameNPC> m_frontiersNPCs = new();
        static readonly List<GameNPC> m_npcs = new();
        static readonly ConcurrentDictionary<string, GameNPC> m_internalIdXNpcs = new();
        static readonly ConcurrentDictionary<string, List<GameNPC>> m_nameXNpcs = new();

		static ConcurrentDictionary<ushort, List<GameNPC>> zoneXNPCs = new ConcurrentDictionary<ushort, List<GameNPC>>();

		public static void AddNPC(GameNPC npc)
		{
			if (npc == null)
				return;

			lock (m_sync)
			{
				if (m_npcs.Contains(npc))
					return;

				m_npcs.Add(npc);
				AddToNameIndex(npc);

				if (!string.IsNullOrWhiteSpace(npc.InternalID))
					m_internalIdXNpcs[npc.InternalID] = npc;

				if (npc.CurrentZone != null)
				{
					//log.Info($"Add NPC {npc.Name} to {npc.CurrentZone.Description}");
					if (!zoneXNPCs.ContainsKey(npc.CurrentZone.ID))
						zoneXNPCs.TryAdd(npc.CurrentZone.ID, new List<GameNPC>());

					zoneXNPCs[npc.CurrentZone.ID].Add(npc);

					if (npc.CurrentZone.IsRvR && npc.CurrentRegionID != 238 && npc.CurrentRegionID != 249)
						m_frontiersNPCs.Add(npc);
				}
			}
        }

		public static void RemoveNPC(GameNPC npc)
		{
			if (npc == null)
				return;

			lock (m_sync)
			{
				m_npcs.Remove(npc);
				m_frontiersNPCs.Remove(npc);
				RemoveFromNameIndex(npc);

				if (!string.IsNullOrWhiteSpace(npc.InternalID))
					m_internalIdXNpcs.TryRemove(new KeyValuePair<string, GameNPC>(npc.InternalID, npc));

				if (npc.CurrentZone != null && zoneXNPCs.TryGetValue(npc.CurrentZone.ID, out List<GameNPC> npcs))
					npcs.Remove(npc);
			}
        }

        public static void UpdateNPCInternalID(GameNPC npc, string oldInternalId, string newInternalId)
        {
            if (npc == null)
                return;

            lock (m_sync)
            {
                if (!m_npcs.Contains(npc))
                    return;

                if (!string.IsNullOrWhiteSpace(oldInternalId))
                    m_internalIdXNpcs.TryRemove(new KeyValuePair<string, GameNPC>(oldInternalId, npc));

                if (!string.IsNullOrWhiteSpace(newInternalId))
                    m_internalIdXNpcs[newInternalId] = npc;
            }
        }

        public static GameNPC GetNPCByInternalID(string internalId)
        {
            if (string.IsNullOrWhiteSpace(internalId))
                return null;

            return m_internalIdXNpcs.TryGetValue(internalId, out GameNPC npc) ? npc : null;
        }

		public static List<GameNPC> GetNPCs()
        {
            lock (m_sync)
                return m_npcs.ToList();
        }

        public static List<GameNPC> GetFrontiersNPCs()
        {
            lock (m_sync)
                return m_frontiersNPCs.ToList();
        }

        public static List<GameNPC> GetNPCOfZoneID(ushort zoneId)
        {
            lock (m_sync)
                return zoneXNPCs.TryGetValue(zoneId, out List<GameNPC> npcs) ? npcs.ToList() : new List<GameNPC>();
        }

        public static GameNPC[] GetNPCsByName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return System.Array.Empty<GameNPC>();

            lock (m_sync)
                return m_nameXNpcs.TryGetValue(name, out List<GameNPC> npcs) ? npcs.ToArray() : System.Array.Empty<GameNPC>();
        }

        public static GameNPC[] GetNPCsByName(string name, eRealm realm)
        {
            return GetNPCsByName(name).Where(npc => npc.Realm == realm).ToArray();
        }

        public static List<GameNPC> GetNPCsByType(System.Type type)
        {
            lock (m_sync)
                return m_npcs.Where(npc => type.IsInstanceOfType(npc)).ToList();
        }

        public static List<GameNPC> GetNPCsByType(System.Type type, eRealm realm)
        {
            lock (m_sync)
                return m_npcs.Where(npc => npc.Realm == realm && type.IsInstanceOfType(npc)).ToList();
        }

        public static List<GameNPC> GetNPCsByType(System.Type type, ushort region)
        {
            lock (m_sync)
                return m_npcs.Where(npc => npc.CurrentRegionID == region && type.IsInstanceOfType(npc)).ToList();
        }

        public static List<GameNPC> GetNPCsByType(System.Type type, eRealm realm, ushort region)
        {
            lock (m_sync)
                return m_npcs.Where(npc => npc.CurrentRegionID == region && npc.Realm == realm && type.IsInstanceOfType(npc)).ToList();
        }

        private static void AddToNameIndex(GameNPC npc)
        {
            if (string.IsNullOrWhiteSpace(npc.Name))
                return;

            if (!m_nameXNpcs.TryGetValue(npc.Name, out List<GameNPC> npcs))
            {
                npcs = new List<GameNPC>();
                m_nameXNpcs.TryAdd(npc.Name, npcs);
            }

            npcs.Add(npc);
        }

        private static void RemoveFromNameIndex(GameNPC npc)
        {
            if (string.IsNullOrWhiteSpace(npc.Name))
                return;

            if (m_nameXNpcs.TryGetValue(npc.Name, out List<GameNPC> npcs))
                npcs.Remove(npc);
        }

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
