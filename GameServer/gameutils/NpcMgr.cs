
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
	//As of 2nd August 2025, this is used to store every GameNPC in the game, and then save their updated LastKillTime to the database if dirty
	public static class NpcMgr
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        const byte Present = 0;
        static readonly System.Threading.Lock m_updateLock = new();
        static readonly ConcurrentDictionary<GameNPC, byte> m_frontiersNPCs = new();
        static readonly ConcurrentDictionary<GameNPC, byte> m_npcs = new();
        static readonly ConcurrentDictionary<string, GameNPC> m_internalIdXNpcs = new();
        static readonly ConcurrentDictionary<string, ConcurrentDictionary<GameNPC, byte>> m_nameXNpcs = new();

		static readonly ConcurrentDictionary<ushort, ConcurrentDictionary<GameNPC, byte>> zoneXNPCs = new();

		public static void AddNPC(GameNPC npc)
		{
			if (npc == null)
				return;

            lock (m_updateLock)
            {
                if (!m_npcs.TryAdd(npc, Present))
                    return;

                AddToNameIndex(npc);

                if (!string.IsNullOrWhiteSpace(npc.InternalID))
                    m_internalIdXNpcs[npc.InternalID] = npc;

                if (npc.CurrentZone != null)
                {
                    //log.Info($"Add NPC {npc.Name} to {npc.CurrentZone.Description}");
                    GetNPCsForZone(npc.CurrentZone.ID).TryAdd(npc, Present);

                    if (npc.CurrentZone.IsRvR && npc.CurrentRegionID != 238 && npc.CurrentRegionID != 249)
                        m_frontiersNPCs.TryAdd(npc, Present);
                }
            }
        }

		public static void RemoveNPC(GameNPC npc)
		{
			if (npc == null)
				return;

            lock (m_updateLock)
            {
                m_npcs.TryRemove(npc, out _);
                m_frontiersNPCs.TryRemove(npc, out _);
                RemoveFromNameIndex(npc);

                if (!string.IsNullOrWhiteSpace(npc.InternalID))
                    m_internalIdXNpcs.TryRemove(new KeyValuePair<string, GameNPC>(npc.InternalID, npc));

                if (npc.CurrentZone != null && zoneXNPCs.TryGetValue(npc.CurrentZone.ID, out ConcurrentDictionary<GameNPC, byte> npcs))
                    npcs.TryRemove(npc, out _);
            }
        }

        public static void UpdateNPCInternalID(GameNPC npc, string oldInternalId, string newInternalId)
        {
            if (npc == null)
                return;

            lock (m_updateLock)
            {
                if (!m_npcs.ContainsKey(npc))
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
            return m_npcs.Keys.ToList();
        }

        public static List<GameNPC> GetFrontiersNPCs()
        {
            return m_frontiersNPCs.Keys.ToList();
        }

        public static List<GameNPC> GetNPCOfZoneID(ushort zoneId)
        {
            return zoneXNPCs.TryGetValue(zoneId, out ConcurrentDictionary<GameNPC, byte> npcs) ? npcs.Keys.ToList() : new List<GameNPC>();
        }

        public static GameNPC[] GetNPCsByName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return System.Array.Empty<GameNPC>();

            return m_nameXNpcs.TryGetValue(name, out ConcurrentDictionary<GameNPC, byte> npcs) ? npcs.Keys.ToArray() : System.Array.Empty<GameNPC>();
        }

        public static GameNPC[] GetNPCsByName(string name, eRealm realm)
        {
            return GetNPCsByName(name).Where(npc => npc.Realm == realm).ToArray();
        }

        public static List<GameNPC> GetNPCsByType(System.Type type)
        {
            return m_npcs.Keys.Where(npc => type.IsInstanceOfType(npc)).ToList();
        }

        public static List<GameNPC> GetNPCsByType(System.Type type, eRealm realm)
        {
            return m_npcs.Keys.Where(npc => npc.Realm == realm && type.IsInstanceOfType(npc)).ToList();
        }

        public static List<GameNPC> GetNPCsByType(System.Type type, ushort region)
        {
            return m_npcs.Keys.Where(npc => npc.CurrentRegionID == region && type.IsInstanceOfType(npc)).ToList();
        }

        public static List<GameNPC> GetNPCsByType(System.Type type, eRealm realm, ushort region)
        {
            return m_npcs.Keys.Where(npc => npc.CurrentRegionID == region && npc.Realm == realm && type.IsInstanceOfType(npc)).ToList();
        }

        private static void AddToNameIndex(GameNPC npc)
        {
            if (string.IsNullOrWhiteSpace(npc.Name))
                return;

            m_nameXNpcs.GetOrAdd(npc.Name, _ => new ConcurrentDictionary<GameNPC, byte>()).TryAdd(npc, Present);
        }

        private static void RemoveFromNameIndex(GameNPC npc)
        {
            if (string.IsNullOrWhiteSpace(npc.Name))
                return;

            if (m_nameXNpcs.TryGetValue(npc.Name, out ConcurrentDictionary<GameNPC, byte> npcs))
                npcs.TryRemove(npc, out _);
        }

        private static ConcurrentDictionary<GameNPC, byte> GetNPCsForZone(ushort zoneId)
        {
            return zoneXNPCs.GetOrAdd(zoneId, _ => new ConcurrentDictionary<GameNPC, byte>());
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
