using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.GameEvents;
using DOL.GS.Spells;
using DOL.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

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
        public void Initialize()
        {
            log.Info("Initializing ItemSearchEngine...");
            _lock.EnterWriteLock();

            try
            {
                Stopwatch watch = Stopwatch.StartNew();
                Dictionary<string, List<GameNPC>> lootListIdXNPCs = new Dictionary<string, List<GameNPC>>(StringComparer.OrdinalIgnoreCase);

                foreach (GameNPC npc in NpcMgr.GetNPCs())
                {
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
                var allTemplates = GameServer.Database.SelectAllObjects<DbItemTemplate>();
                foreach (var template in allTemplates)
                {
                    AddItemInternal(template, lootListIdXNPCs);
                }
                 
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

        public string SpellTypeToFriendlyName(string typename)
        {
            switch (typename)
            {
                case "AblativeArmor":
                    return "Ablative";
                case "DamageAdd":
                    return "Damage Add";
                case "DamageOverTime":
                    return "DoT";
                case "DirectDamage":
                    return "DD";
                case "PowerHeal":
                    return "Power Heal";

            }
            return typename;
        }
        private bool AddItemInternal(DbItemTemplate item, Dictionary<string, List<GameNPC>> lootListIdXNPCs)
        {

            item.Utility = Math.Round(item.GetTotalUtility(), 1);
            ItemDatabaseItem dbItem = new ItemDatabaseItem(item);
             

            



            var lootListIds = LootGeneratorTemplateSets.GetLootListIDsForItem(item.Id_nb.ToLower());
            dbItem.MobsThatDrop = new List<MobThatDropItem>();
            foreach (string lootListId in lootListIds)
            {
                // List<GameNPC> npcsWhichDrop = GetNPCsWithLootListID(lootListId);
                List<GameNPC> npcsWhichDrop = lootListIdXNPCs.ContainsKey(lootListId) ? lootListIdXNPCs[lootListId] : null;
                if (npcsWhichDrop != null && npcsWhichDrop.Count > 0)
                {
                    dbItem.MobsThatDrop.AddRange(npcsWhichDrop.GroupBy(a => new { name = a.Name, zoneName = a.CurrentZone?.Description }).Select(a => new MobThatDropItem()
                    {
                        Name = a.FirstOrDefault().Name,
                        ZoneName = a.FirstOrDefault()?.CurrentZone?.Description,
                        ZoneID = a.FirstOrDefault()?.CurrentZone != null ? a.FirstOrDefault().CurrentZone.ID : (ushort)1,
                        Level = a.FirstOrDefault().Level
                    }).ToList());
                    addedMobDataCount += npcsWhichDrop.Count;
                } 
            }
            if (dbItem.MobsThatDrop.Count > 0)
            {
                if (item.ProcSpellID > 0)
                {
                    Spell spell = SkillBase.GetSpellByID(item.ProcSpellID);
                    if (spell != null)
                    {
                        dbItem.ProcType = SpellTypeToFriendlyName(spell.SpellType.ToString());


                    }
                    if (!allProcTypes[(eRealm)item.Realm].Contains(dbItem.ProcType))
                    {
                        allProcTypes[(eRealm)item.Realm].Add(dbItem.ProcType);
                    }

                    if ((eRealm)item.Realm == eRealm.None)
                    {
                        if (!allProcTypes[eRealm.Albion].Contains(dbItem.ProcType))
                        {
                            allProcTypes[eRealm.Albion].Add(dbItem.ProcType);
                        }
                        if (!allProcTypes[eRealm.Midgard].Contains(dbItem.ProcType))
                        {
                            allProcTypes[eRealm.Midgard].Add(dbItem.ProcType);
                        }
                        if (!allProcTypes[eRealm.Hibernia].Contains(dbItem.ProcType))
                        {
                            allProcTypes[eRealm.Hibernia].Add(dbItem.ProcType);
                        }
                    }

                }
                if (item.SpellID > 0)
                {
                    Spell spell = SkillBase.GetSpellByID(item.SpellID);
                    if (spell != null)
                    {
                        dbItem.ChargeType = SpellTypeToFriendlyName(spell.SpellType.ToString());


                        if (!allChargeTypes[(eRealm)item.Realm].Contains(dbItem.ChargeType))
                        {
                            allChargeTypes[(eRealm)item.Realm].Add(dbItem.ChargeType);
                        }

                        if ((eRealm)item.Realm == eRealm.None)
                        {

                            if (!allChargeTypes[eRealm.Albion].Contains(dbItem.ChargeType))
                            {
                                allChargeTypes[eRealm.Albion].Add(dbItem.ChargeType);
                            }
                            if (!allChargeTypes[eRealm.Midgard].Contains(dbItem.ChargeType))
                            {
                                allChargeTypes[eRealm.Midgard].Add(dbItem.ChargeType);
                            }
                            if (!allChargeTypes[eRealm.Hibernia].Contains(dbItem.ChargeType))
                            {
                                allChargeTypes[eRealm.Hibernia].Add(dbItem.ChargeType);
                            }
                        }
                    }

                }
            }
            if (!_allItems.Add(dbItem))
                return false;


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
