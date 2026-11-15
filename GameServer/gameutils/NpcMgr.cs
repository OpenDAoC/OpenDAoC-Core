
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
	public readonly record struct NpcMgrMemoryStats(
		int TrackedNpcCount,
		int ActiveNpcCount,
		int InactiveNpcCount,
		int DeletedNpcCount,
		int FrontierNpcCount,
		int InternalIdEntryCount,
		int NameBucketCount,
		long NameMembershipCount,
		int ZoneBucketCount,
		long ZoneMembershipCount,
		int ZoneReverseEntryCount);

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
        static readonly ConcurrentDictionary<GameNPC, ushort> m_npcXZone = new();

		static readonly ConcurrentDictionary<ushort, ConcurrentDictionary<GameNPC, byte>> zoneXNPCs = new();

		public static void AddNPC(GameNPC npc)
		{
			if (npc == null)
				return;

            lock (m_updateLock)
            {
                // TryAdd (not an early-return guard) because a mob expected to respawn (see RemoveNPC)
                // is left in m_npcs while dead, so it'll already be present when it comes back to life.
                // The indexes below still need to be repopulated in that case since RemoveNPC always
                // clears them.
                m_npcs.TryAdd(npc, Present);

                AddToNameIndex(npc);

                if (!string.IsNullOrWhiteSpace(npc.InternalID))
                    m_internalIdXNpcs[npc.InternalID] = npc;

                if (npc.CurrentZone != null)
                {
                    //log.Info($"Add NPC {npc.Name} to {npc.CurrentZone.Description}");
                    AddToZoneIndex(npc, npc.CurrentZone);

                    if (npc.CurrentZone.IsRvR && npc.CurrentRegionID != OldThidranki.RegionId && npc.CurrentRegionID != 249)
                        m_frontiersNPCs.TryAdd(npc, Present);
                }
            }
        }

		/// <summary>
		/// Removes an NPC that's left the world. Mobs expected to respawn (RespawnInterval > 0) are kept in
		/// m_npcs (and thus GetNPCs()) while dead so GM tooling (e.g. /mob respawncheck) can find and
		/// diagnose them; they're re-registered normally via AddNPC once they respawn. Everything else
		/// (name/zone/frontier/internalId indexes) is always cleared, since those feed live gameplay systems
		/// (quest generation, map markers, town invasion AI) that must not see dead NPCs as valid candidates.
		/// Use ForceRemoveNPC for permanent deletion.
		/// </summary>
		public static void RemoveNPC(GameNPC npc)
		{
			if (npc == null)
				return;

            lock (m_updateLock)
            {
                if (npc.RespawnInterval <= 0)
                    m_npcs.TryRemove(npc, out _);

                m_frontiersNPCs.TryRemove(npc, out _);
                RemoveFromNameIndex(npc);

                if (!string.IsNullOrWhiteSpace(npc.InternalID))
                    m_internalIdXNpcs.TryRemove(new KeyValuePair<string, GameNPC>(npc.InternalID, npc));

                RemoveFromZoneIndex(npc);
            }
        }

		/// <summary>
		/// Fully forgets an NPC regardless of its RespawnInterval. Call this on permanent removal
		/// (e.g. GameNPC.DeleteFromDatabase), otherwise a permanently-deleted mob that had a respawn
		/// interval would linger in GetNPCs() forever since it'll never come back to clear itself out.
		/// </summary>
		public static void ForceRemoveNPC(GameNPC npc)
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

                RemoveFromZoneIndex(npc);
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

        public static void UpdateNPCName(GameNPC npc, string oldName, string newName)
        {
            if (npc == null || string.Equals(oldName, newName, System.StringComparison.Ordinal))
                return;

            lock (m_updateLock)
            {
                if (!m_npcs.ContainsKey(npc))
                    return;

                RemoveFromNameIndex(npc, oldName);
                AddToNameIndex(npc);
            }
        }

        public static void UpdateNPCZone(GameNPC npc, Zone newZone)
        {
            if (npc == null)
                return;

            lock (m_updateLock)
            {
                if (!m_npcs.ContainsKey(npc))
                    return;

                if (newZone != null
                    && m_npcXZone.TryGetValue(npc, out ushort indexedZoneId)
                    && indexedZoneId == newZone.ID)
                    return;

                RemoveFromZoneIndex(npc);

                if (newZone != null)
                {
                    AddToZoneIndex(npc, newZone);

                    if (newZone.IsRvR && npc.CurrentRegionID != OldThidranki.RegionId && npc.CurrentRegionID != 249)
                        m_frontiersNPCs.TryAdd(npc, Present);
                    else
                        m_frontiersNPCs.TryRemove(npc, out _);
                }
                else
                {
                    m_frontiersNPCs.TryRemove(npc, out _);
                }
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

        public static bool HasUniqueName(string name)
        {
            return !string.IsNullOrWhiteSpace(name)
                && m_nameXNpcs.TryGetValue(name, out ConcurrentDictionary<GameNPC, byte> npcs)
                && npcs.Count == 1;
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

        public static NpcMgrMemoryStats GetMemoryStats()
        {
            int activeNpcCount = 0;
            int inactiveNpcCount = 0;
            int deletedNpcCount = 0;

            foreach (GameNPC npc in m_npcs.Keys)
            {
                switch (npc.ObjectState)
                {
                    case GameObject.eObjectState.Active:
                        activeNpcCount++;
                        break;
                    case GameObject.eObjectState.Inactive:
                        inactiveNpcCount++;
                        break;
                    case GameObject.eObjectState.Deleted:
                        deletedNpcCount++;
                        break;
                }
            }

            long nameMembershipCount = 0;
            foreach (ConcurrentDictionary<GameNPC, byte> npcs in m_nameXNpcs.Values)
                nameMembershipCount += npcs.Count;

            long zoneMembershipCount = 0;
            foreach (ConcurrentDictionary<GameNPC, byte> npcs in zoneXNPCs.Values)
                zoneMembershipCount += npcs.Count;

            return new NpcMgrMemoryStats(
                m_npcs.Count,
                activeNpcCount,
                inactiveNpcCount,
                deletedNpcCount,
                m_frontiersNPCs.Count,
                m_internalIdXNpcs.Count,
                m_nameXNpcs.Count,
                nameMembershipCount,
                zoneXNPCs.Count,
                zoneMembershipCount,
                m_npcXZone.Count);
        }

        private static void AddToNameIndex(GameNPC npc)
        {
            if (string.IsNullOrWhiteSpace(npc.Name))
                return;

            m_nameXNpcs.GetOrAdd(npc.Name, _ => new ConcurrentDictionary<GameNPC, byte>()).TryAdd(npc, Present);
        }

        private static void RemoveFromNameIndex(GameNPC npc)
        {
            RemoveFromNameIndex(npc, npc.Name);
        }

        private static void RemoveFromNameIndex(GameNPC npc, string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return;

            if (m_nameXNpcs.TryGetValue(name, out ConcurrentDictionary<GameNPC, byte> npcs))
            {
                npcs.TryRemove(npc, out _);

                // Avoid retaining one empty nested dictionary for every name that has ever existed.
                if (npcs.IsEmpty)
                    m_nameXNpcs.TryRemove(new KeyValuePair<string, ConcurrentDictionary<GameNPC, byte>>(name, npcs));
            }
        }

        private static ConcurrentDictionary<GameNPC, byte> GetNPCsForZone(ushort zoneId)
        {
            return zoneXNPCs.GetOrAdd(zoneId, _ => new ConcurrentDictionary<GameNPC, byte>());
        }

        private static void AddToZoneIndex(GameNPC npc, Zone zone)
        {
            if (zone == null)
                return;

            if (m_npcXZone.TryGetValue(npc, out ushort oldZoneId) && oldZoneId != zone.ID)
                RemoveFromZoneIndex(npc);

            GetNPCsForZone(zone.ID).TryAdd(npc, Present);
            m_npcXZone[npc] = zone.ID;
        }

        private static void RemoveFromZoneIndex(GameNPC npc)
        {
            if (!m_npcXZone.TryRemove(npc, out ushort zoneId)
                || !zoneXNPCs.TryGetValue(zoneId, out ConcurrentDictionary<GameNPC, byte> npcs))
                return;

            npcs.TryRemove(npc, out _);

            if (npcs.IsEmpty)
                zoneXNPCs.TryRemove(new KeyValuePair<ushort, ConcurrentDictionary<GameNPC, byte>>(zoneId, npcs));
        }

        // Dirty is currently only set for LastKillTime, NOTHING else - 2nd August 2025
        public static int SaveNPCs()
		{
            int dirtyNPCs = 0;

            foreach (GameNPC npc in m_npcs.Keys)
            {
                if (npc == null || !npc.Dirty)
                    continue;

                if (!npc.IsNamed && npc is not IGameEpicNpc)
                    continue;

                npc.SaveBlackthornRelatedInfo();
                dirtyNPCs++;
            }

            return dirtyNPCs;
        }


    }
}
