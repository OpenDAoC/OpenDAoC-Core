using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.Logging;

namespace DOL.GS
{
    public static class MarketCache
    {
        private static readonly Logger log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static MarketSearchEngine _searchEngine = new();

        public static int ItemCount => _searchEngine.ItemCount;

        public static bool Initialize()
        {
            if (log.IsInfoEnabled)
                log.Info("Building Market Cache...");

            if (_searchEngine != null)
            {
                _searchEngine.Dispose();
                _searchEngine = new();
            }

            try
            {
                WhereClause filterBySlot = DB.Column("SlotPosition").IsGreaterOrEqualTo((int)eInventorySlot.Consignment_First).And(DB.Column("SlotPosition").IsLessOrEqualTo((int)eInventorySlot.Consignment_Last));
                List<DbInventoryItem> list = DOLDB<DbInventoryItem>.SelectObjects(filterBySlot);
                LoadConsignmentLots(ownerByLot: out Dictionary<int, string> consignmentOwnerByLot, lotByOwner: out Dictionary<string, ushort> consignmentLotByOwner);
                List<DbInventoryItem> correctedItems = new();

                foreach (DbInventoryItem item in list)
                {
                    ushort expectedLot = GetExpectedLot(item: item, consignmentOwnerByLot: consignmentOwnerByLot, consignmentLotByOwner: consignmentLotByOwner);

                    if (item.OwnerLot != expectedLot)
                    {
                        if (log.IsWarnEnabled)
                            log.Warn($"Market Cache: correcting {nameof(DbInventoryItem.OwnerLot)} of '{item.Name}' ({item.ObjectId}, owner {item.OwnerID}) from {item.OwnerLot} to {expectedLot}.");

                        item.OwnerLot = expectedLot;
                        correctedItems.Add(item);
                    }

                    _searchEngine.AddItem(GameInventoryItem.Create(item));
                }

                if (correctedItems.Count > 0)
                    GameServer.Database.SaveObject(correctedItems);

                if (log.IsInfoEnabled)
                    log.Info($"Market Cache initialized with {_searchEngine.ItemCount} items ({correctedItems.Count} lot corrections).");
            }
            catch (Exception ex)
            {
                if (log.IsErrorEnabled)
                    log.Error("Failed to initialize Market Cache.", ex);

                return false;
            }

            return true;
        }

        // Read from the DB rather than HouseMgr, which only holds houses of loaded housing regions.
        private static void LoadConsignmentLots(out Dictionary<int, string> ownerByLot, out Dictionary<string, ushort> lotByOwner)
        {
            ownerByLot = new();
            lotByOwner = new();

            foreach (DbHouse house in GameServer.Database.SelectAllObjects<DbHouse>())
            {
                if (!house.HasConsignment || string.IsNullOrEmpty(house.OwnerID))
                    continue;

                ownerByLot.TryAdd(house.HouseNumber, house.OwnerID);
                lotByOwner.TryAdd(house.OwnerID, (ushort) house.HouseNumber);
            }
        }

        // Consignment merchants list items by owner, so an item's lot must be a house its owner currently owns with a merchant, or 0.
        private static ushort GetExpectedLot(DbInventoryItem item, IReadOnlyDictionary<int, string> consignmentOwnerByLot, IReadOnlyDictionary<string, ushort> consignmentLotByOwner)
        {
            if (string.IsNullOrEmpty(item.OwnerID))
                return 0;

            if (item.OwnerLot > 0 && consignmentOwnerByLot.TryGetValue(item.OwnerLot, out string lotOwner) && lotOwner == item.OwnerID)
                return item.OwnerLot;

            return consignmentLotByOwner.TryGetValue(item.OwnerID, out ushort lot) ? lot : (ushort) 0;
        }

        public static bool AddItem(DbInventoryItem item)
        {
            if (item == null)
                return false;

            if (!_searchEngine.AddItem(item))
            {
                if (log.IsErrorEnabled)
                    log.Error($"Attempted to add duplicate item to Market Cache {item.ObjectId}");

                return false;
            }

            return true;
        }

        public static bool RemoveItem(DbInventoryItem item)
        {
            if (item == null)
                return false;

            return _searchEngine.RemoveItem(item);
        }

        public static bool UpdateItem<TState>(DbInventoryItem item, Action<DbInventoryItem, TState> updateAction, TState state)
        {
            if (item == null)
                return false;

            // There is no elegant way to update an item in the search engine, so we remove and re-add it.

            if (!RemoveItem(item))
                return false;

            updateAction(item, state);
            return AddItem(item);
        }

        public static IEnumerable<DbInventoryItem> SearchItems(in ItemQuery query)
        {
            return _searchEngine.Search(query);
        }
    }
}
