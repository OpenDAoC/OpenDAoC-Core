using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Housing;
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
                Dictionary<string, ushort> consignmentLotsByOwner = GetConsignmentLotsByOwner();
                List<DbInventoryItem> correctedItems = new();

                foreach (DbInventoryItem item in list)
                {
                    ushort expectedLot = GetExpectedLot(item: item, consignmentLotsByOwner: consignmentLotsByOwner);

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

        // Consignment merchants aren't spawned yet at this point, so rely on the house and merchant DB state instead.
        private static Dictionary<string, ushort> GetConsignmentLotsByOwner()
        {
            Dictionary<string, ushort> lotsByOwner = new();

            foreach (DbHouseConsignmentMerchant houseCm in DOLDB<DbHouseConsignmentMerchant>.SelectObjects(DB.Column("HouseNumber").IsGreaterThan(0)))
            {
                if (HouseMgr.GetHouse(houseCm.HouseNumber) is House house && house.DatabaseItem.HasConsignment && !string.IsNullOrEmpty(house.OwnerID))
                    lotsByOwner.TryAdd(house.OwnerID, (ushort) house.HouseNumber);
            }

            return lotsByOwner;
        }

        // Consignment merchants list items by owner, so an item's lot must be a house its owner currently owns with a merchant, or 0.
        private static ushort GetExpectedLot(DbInventoryItem item, IReadOnlyDictionary<string, ushort> consignmentLotsByOwner)
        {
            if (string.IsNullOrEmpty(item.OwnerID))
                return 0;

            if (item.OwnerLot > 0 && HouseMgr.GetHouse(item.OwnerLot) is House house && house.DatabaseItem.HasConsignment && house.OwnerID == item.OwnerID)
                return item.OwnerLot;

            return consignmentLotsByOwner.TryGetValue(item.OwnerID, out ushort lot) ? lot : (ushort) 0;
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
