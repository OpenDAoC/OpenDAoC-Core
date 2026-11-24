using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.GS.GameEvents;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Query structure for searching item templates
    /// </summary>
    public readonly struct ItemTemplateQuery
    {
        public readonly string Name { get; init; }
        public readonly eObjectType? ObjectType { get; init; }
        public readonly int? MinLevel { get; init; }
        public readonly int? MaxLevel { get; init; }
        public readonly eRealm? Realm { get; init; }

        public bool HasAny =>
            !string.IsNullOrEmpty(Name) ||
            ObjectType.HasValue ||
            MinLevel.HasValue ||
            MaxLevel.HasValue ||
            Realm.HasValue;
    }

    /// <summary>
    /// Search engine for item templates, modeled after MarketSearchEngine
    /// Provides fast indexed searching across all item templates in the database
    /// </summary>
    public class ItemSearchEngine : IDisposable
    {
        private static readonly Logger log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private readonly ReaderWriterLockSlim _lock = new();
        private readonly HashSet<ItemDatabaseItem> _allItems = new();
        private readonly Dictionary<string, ItemDatabaseItem> _byId = new(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, List<GameNPC>> _lootListIdXNPCs = new(StringComparer.OrdinalIgnoreCase);
        private HashSet<string> _questRewardIds = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<eRealm, HashSet<ItemDatabaseItem>> _byRealm = new();
        private readonly Dictionary<int, HashSet<ItemDatabaseItem>> _bySlot = new();
        private readonly Dictionary<bool, HashSet<ItemDatabaseItem>> _byCrafted = new();
        private readonly Dictionary<bool, HashSet<ItemDatabaseItem>> _byVisual = new();
        private readonly Dictionary<string, HashSet<ItemDatabaseItem>> _byOwner = new();

        public int ItemCount
        {
            get
            {
                _lock.EnterReadLock();
                try
                {
                    return _allItems.Count;
                }
                finally
                {
                    _lock.ExitReadLock();
                }
            }
        }
        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {

        }

        static List<int> forbiddenZones = new List<int>() { 30, 73, 130, 237 };

        /// <summary>
        /// Initialize the search engine by loading all item templates from the database
        /// </summary>
        public void Initialize(List<DbItemTemplate> allTemplates)
        {
            log.Info("Initializing ItemSearchEngine...");
            _lock.EnterWriteLock();

            try
            {
                Stopwatch watch = Stopwatch.StartNew();
                Dictionary<string, List<GameNPC>> lootListIdXNPCs = new Dictionary<string, List<GameNPC>>(StringComparer.OrdinalIgnoreCase);

                foreach (GameNPC npc in NpcMgr.GetNPCs())
                {
                    if (npc == null) continue;
                    if (forbiddenZones.Contains(npc.CurrentRegionID)) continue;
                    if (!BTUtils.IsRegionInGame(npc.CurrentRegionID)) continue;

                    if (!string.IsNullOrEmpty(npc.LootListID))
                    {
                        if (!lootListIdXNPCs.ContainsKey(npc.LootListID))
                        {
                            lootListIdXNPCs.Add(npc.LootListID, new());
                        }
                        lootListIdXNPCs[npc.LootListID].Add(npc);
                    }
                } 
                _lootListIdXNPCs = lootListIdXNPCs;
                var dropSourcesByLootList = new Dictionary<string, List<MobThatDropItem>>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in lootListIdXNPCs)
                    dropSourcesByLootList.Add(entry.Key, BuildDropSources(entry.Value));
                foreach (var template in allTemplates)
                {
                    AddItemInternal(template, lootListIdXNPCs, dropSourcesByLootList);
                }
                 
                ZoneBestiary.Build(_allItems);
                System.IO.File.WriteAllText($"charges.json", Newtonsoft.Json.JsonConvert.SerializeObject(allChargeTypes));
                System.IO.File.WriteAllText($"procs.json", Newtonsoft.Json.JsonConvert.SerializeObject(allProcTypes));

                watch.Stop();

                log.Info($"ItemSearchEngine initialized with {_allItems.Count} item templates, took {watch.ElapsedMilliseconds}ms");
                log.Info($"ItemSearchEngine initialized with {_allItems.Count} item templates, took {watch.ElapsedMilliseconds}ms");
                log.Info($"ItemSearchEngine initialized with {_allItems.Count} item templates, took {watch.ElapsedMilliseconds}ms");
            }
            finally
            {
                _lock.ExitWriteLock();
            }
            BrokenItemsGen.Start(_allItems);
        }
         
        List<GameNPC> GetNPCsWithLootListID(string id)
        {
            List<GameNPC> npcs = new List<GameNPC>();
            foreach (GameNPC npc in NpcMgr.GetNPCs())
            {
                if (npc.LootListID.ToLower() == id) npcs.Add(npc);
            }
            return npcs;
        }

        int addedMobDataCount = 0;
        Dictionary<eRealm, List<string>> allChargeTypes = new Dictionary<eRealm, List<string>>()
        {
            { eRealm.None, new List<string>() },
            { eRealm.Albion, new List<string>() },
            { eRealm.Midgard, new List<string>() },
            { eRealm.Hibernia, new List<string>() },
        };
        Dictionary<eRealm, List<string>> allProcTypes = new Dictionary<eRealm, List<string>>()
        {

            { eRealm.None, new List<string>() },
            { eRealm.Albion, new List<string>() },
            { eRealm.Midgard, new List<string>() },
            { eRealm.Hibernia, new List<string>() },
        };

        private static void TrackTypeForRealm(Dictionary<eRealm, List<string>> typesByRealm, eRealm realm, string friendlyName)
        {
            if (string.IsNullOrEmpty(friendlyName))
                return;

            if (typesByRealm.TryGetValue(realm, out List<string> types) && !types.Contains(friendlyName))
                types.Add(friendlyName);

            if (realm != eRealm.None)
                return;

            TrackTypeForRealm(typesByRealm, eRealm.Albion, friendlyName);
            TrackTypeForRealm(typesByRealm, eRealm.Midgard, friendlyName);
            TrackTypeForRealm(typesByRealm, eRealm.Hibernia, friendlyName);
        }

        internal static List<MobThatDropItem> BuildDropSources(IReadOnlyList<GameNPC> npcs)
        {
            var sources = new List<MobThatDropItem>();
            var seen = new HashSet<(string Name, string ZoneName)>();
            foreach (GameNPC npc in npcs)
            {
                Zone zone = npc.CurrentZone;
                if (!seen.Add((npc.Name, zone?.Description))) continue;
                sources.Add(new MobThatDropItem
                {
                    Name = npc.Name,
                    ZoneName = zone?.Description,
                    ZoneID = zone?.ID ?? (ushort)1,
                    Level = npc.Level
                });
            }
            return sources;
        }

        private bool AddItemInternal(DbItemTemplate item, Dictionary<string, List<GameNPC>> lootListIdXNPCs,
            IReadOnlyDictionary<string, List<MobThatDropItem>> startupDropSources = null)
        {

            item.Utility = Math.Round(ItemUtilityCalculator.GetTotalUtility(item), 1);
            ItemDatabaseItem dbItem = new ItemDatabaseItem(item);
             

            



            var lootListIds = LootGeneratorTemplateSets.GetLootListIDsForItem(item.Id_nb.ToLower());
            dbItem.MobsThatDrop = new List<MobThatDropItem>();
            foreach (string lootListId in lootListIds)
            {
                // List<GameNPC> npcsWhichDrop = GetNPCsWithLootListID(lootListId);
                List<GameNPC> npcsWhichDrop = lootListIdXNPCs.ContainsKey(lootListId) ? lootListIdXNPCs[lootListId] : null;
                if (npcsWhichDrop != null && npcsWhichDrop.Count > 0)
                {
                    if (startupDropSources != null && startupDropSources.TryGetValue(lootListId, out List<MobThatDropItem> sources))
                    {
                        // Keep each item's mutable source objects independent.
                        foreach (MobThatDropItem source in sources)
                            dbItem.MobsThatDrop.Add(new MobThatDropItem(source));
                    }
                    else
                        dbItem.MobsThatDrop.AddRange(BuildDropSources(npcsWhichDrop));
                    addedMobDataCount += npcsWhichDrop.Count;
                } 
            }
            dbItem.ProcType = ItemSpellTypeCache.GetFriendlyNameBySpellId(item.ProcSpellID);
            dbItem.ChargeType = ItemSpellTypeCache.GetFriendlyNameBySpellId(item.SpellID);
            if (dbItem.MobsThatDrop.Count > 0)
            {
                TrackTypeForRealm(allProcTypes, (eRealm)item.Realm, dbItem.ProcType);

                TrackTypeForRealm(allChargeTypes, (eRealm)item.Realm, dbItem.ChargeType);
            }
            if (!_allItems.Add(dbItem))
                return false;
            _byId[item.Id_nb] = dbItem;


            AddToIndex<eRealm>(_byRealm, (eRealm)item.Realm, dbItem);
            if (dbItem.Realm == (byte)eRealm.None)
            {
                AddToIndex<eRealm>(_byRealm, eRealm.Albion, dbItem);
                AddToIndex<eRealm>(_byRealm, eRealm.Midgard, dbItem);
                AddToIndex<eRealm>(_byRealm, eRealm.Hibernia, dbItem);
            } else
            {
                AddToIndex<eRealm>(_byRealm, (eRealm)item.Realm, dbItem);

            }

            /*
             * 
             * item.MobsThatDrop { mobName, zoneName } 
             * item.MerchantsThatSell { mobName, zoneName }
             * 
             */


            // AddToIndex(_bySlot, GetClientSlot(item), item);
            //AddToIndex(_byCrafted, item.IsCrafted, item);
            // AddToIndex(_byVisual, item.Effect > 0, item);

            return true;
        } 

        // Cold startup/reload operation. Replace snapshots rather than mutating items
        // already returned to concurrent searches. Templates come from StartDbCache.
        internal void UpdateQuestRewards(IReadOnlyList<DbItemTemplate> templates,
            IReadOnlyDictionary<string, IReadOnlyList<ItemQuestRewardSource>> sources)
        {
            _lock.EnterWriteLock();
            try
            {
                Dictionary<string, DbItemTemplate> affected = new(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < templates.Count; i++)
                {
                    DbItemTemplate template = templates[i];
                    if (template != null && (_questRewardIds.Contains(template.Id_nb) || sources.ContainsKey(template.Id_nb)))
                        affected[template.Id_nb] = template;
                }
                // Also remove old sources if a template disappeared from the cache.
                foreach (string id in _questRewardIds)
                    if (!affected.ContainsKey(id) && _byId.TryGetValue(id, out ItemDatabaseItem previous))
                        affected[id] = previous;
                foreach (var pair in affected)
                {
                    if (_byId.TryGetValue(pair.Key, out ItemDatabaseItem previous))
                    {
                        _allItems.Remove(previous);
                        foreach (HashSet<ItemDatabaseItem> realmItems in _byRealm.Values)
                            realmItems.Remove(previous);
                    }
                    DOL.GS.API.AppInventoryItemDtoCache.Invalidate(pair.Value);
                    AddItemInternal(pair.Value, _lootListIdXNPCs);
                    _byId[pair.Key].QuestRewards = sources.TryGetValue(pair.Key, out var rewards)
                        ? rewards : Array.Empty<ItemQuestRewardSource>();
                }
                _questRewardIds = new HashSet<string>(sources.Keys, StringComparer.OrdinalIgnoreCase);
            }
            finally { _lock.ExitWriteLock(); }
        }

        internal void PublishAbilityTypes()
        {
            _lock.EnterWriteLock();
            try
            {
                foreach (List<string> types in allProcTypes.Values) types.Clear();
                foreach (List<string> types in allChargeTypes.Values) types.Clear();
                foreach (ItemDatabaseItem item in _allItems)
                {
                    if (!item.HasKnownSource) continue;
                    TrackTypeForRealm(allProcTypes, (eRealm)item.Realm, item.ProcType);
                    TrackTypeForRealm(allChargeTypes, (eRealm)item.Realm, item.ChargeType);
                }
                System.IO.File.WriteAllText("charges.json", Newtonsoft.Json.JsonConvert.SerializeObject(allChargeTypes));
                System.IO.File.WriteAllText("procs.json", Newtonsoft.Json.JsonConvert.SerializeObject(allProcTypes));
            }
            finally { _lock.ExitWriteLock(); }
        }

        /// <summary>
        /// Search for item templates matching the query
        /// </summary>
        public IEnumerable<ItemDatabaseItem> Search(in ItemQuery query)
        {
            _lock.EnterReadLock();

            try
            {
                List<HashSet<ItemDatabaseItem>> resultSets = GetMatchingSets(query);

                if (resultSets == null || resultSets.Count == 0)
                    return query.HasAny ? Array.Empty<ItemDatabaseItem>() : new List<ItemDatabaseItem>(_allItems);

                // Start with a copy of the smallest set for efficiency
                HashSet<ItemDatabaseItem> smallestSet = resultSets[0];
                int minCount = smallestSet.Count;

                for (int i = 1; i < resultSets.Count; i++)
                {
                    HashSet<ItemDatabaseItem> set = resultSets[i];
                    if (set.Count < minCount)
                    {
                        minCount = set.Count;
                        smallestSet = set;
                    }
                }

                if (smallestSet.Count == 0)
                    return Array.Empty<ItemDatabaseItem>();

                // Copy the smallest set, then intersect with the others
                HashSet<ItemDatabaseItem> finalResult = new HashSet<ItemDatabaseItem>(smallestSet);

                for (int i = 0; i < resultSets.Count; i++)
                {
                    if (resultSets[i] == smallestSet)
                        continue;

                    finalResult.IntersectWith(resultSets[i]);

                    if (finalResult.Count == 0)
                        break;
                }

                return finalResult;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }

        private List<HashSet<ItemDatabaseItem>> GetMatchingSets(in ItemQuery query)
        {
            List<HashSet<ItemDatabaseItem>> sets = new();


            if (query.Realm.HasValue)
            {
                if (_byRealm.TryGetValue(query.Realm.Value, out var realmSet))
                {
                    sets.Add(realmSet);
                }
                else
                    return null;

            }

            if (query.Slot.HasValue)
            {
                if (_bySlot.TryGetValue(query.Slot.Value, out var slotSet))
                    sets.Add(slotSet);
                else
                    return null;
            }

            if (query.IsCrafted.HasValue)
            {
                if (_byCrafted.TryGetValue(query.IsCrafted.Value, out var craftedSet))
                    sets.Add(craftedSet);
                else
                    return null;
            }

            if (query.HasVisual.HasValue)
            {
                if (_byVisual.TryGetValue(query.HasVisual.Value, out var visualSet))
                    sets.Add(visualSet);
                else
                    return null;
            }

            if (!string.IsNullOrEmpty(query.Owner))
            {
                if (_byOwner.TryGetValue(query.Owner, out var ownerSet))
                    sets.Add(ownerSet);
                else
                    return null;
            }
            return sets;
        }

        private static void AddToIndex<TKey>(Dictionary<TKey, HashSet<ItemDatabaseItem>> index, TKey key, ItemDatabaseItem item)
        {
            if (!index.TryGetValue(key, out var set))
            {
                set = new HashSet<ItemDatabaseItem>();
                index[key] = set;
            }

            set.Add(item);
        }

        private static void RemoveFromIndex<TKey>(Dictionary<TKey, HashSet<ItemDatabaseItem>> index, TKey key, ItemDatabaseItem item)
        {
            if (!index.TryGetValue(key, out var set))
                return;

            set.Remove(item);

            if (set.Count == 0)
                index.Remove(key);
        }

        public void Dispose()
        {
            GC.SuppressFinalize(this);
            _lock.Dispose();
        }
    }
    public class ItemDatabaseItem : DbItemTemplate
    {
        public ItemDatabaseItem(DbItemTemplate item) : base(item)
        {
            MobsThatDrop = new List<MobThatDropItem>();
        }
        public List<MobThatDropItem> MobsThatDrop
        {
            get;
            set;
        }
        public IReadOnlyList<ItemQuestRewardSource> QuestRewards { get; set; } = Array.Empty<ItemQuestRewardSource>();
        public bool HasKnownSource => MobsThatDrop.Count > 0 || QuestRewards.Count > 0;
        public bool IsUnlocked(IReadOnlySet<ushort> unlockedZoneIds, IReadOnlySet<string> discoveredSpecies = null) =>
            QuestRewards.Count > 0 || ExplorationProgressService.HasUnlockedDrop(MobsThatDrop, unlockedZoneIds, discoveredSpecies);
        public string ProcType { get; set; }
        public string ChargeType { get; set; }
    }
    public class MobThatDropItem
    {
        public MobThatDropItem()
        {
        }
        public MobThatDropItem(MobThatDropItem it)
        {
            Name = it.Name;
            Level = it.Level;
            ZoneName = it.ZoneName;
            ZoneID = it.ZoneID;
        }
        public string Name
        {
            get;
            set;
        }
        public byte Level
        {
            get;
            set;
        }
        public string ZoneName
        {
            get;
            set;
        }
        public ushort ZoneID
        {
            get;
            set;
        }
    }
}
