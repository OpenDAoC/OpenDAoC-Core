using DOL.Database;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using static DOL.GS.MarketSearch;

namespace DOL.GS
{
    public class ItemSearchCriteria
    {
        public int objectType { get; set; }
        public int itemType { get; set; }
    }

    public class MarketSearchDto
    {
        public int? realm
        {
            get;
            set;
        }
        public string searchTerm
        {
            get;
            set;
        }
        public string accountName
        {
            get;
            set;
        }
        public string searchType
        {
            get;
            set;
        }
        public int objectType
        {
            get; set;
        }
        public int typeDamage
        {
            get;
            set;
        }
        public int itemType
        {
            get;
            set;
        }
        public int minUtility
        {
            get;
            set;
        }
        public List<ItemSearchCriteria> searchCriteria { get; set; }
        public bool effects
        {
            get;
            set;
        }
        public bool useableOnly
        {
            get;
            set;
        }
        public bool useableInLeftHandOnly
        {
            get;
            set;
        }
        public int handFilter
        {
            get;
            set;
        }
        public int quality
        {
            get;
            set;
        }
        public int minQuality
        {
            get;
            set;
        }
        public string sortByDirection
        {
            get;
            set;
        }
        public string sortBy
        {
            get;
            set;
        }
        public int page
        {
            get;
            set;
        }
        public int minLevel
        {
            get;
            set;
        }
        public int maxLevel
        {
            get;
            set;
        }
        public int maxPrice { get; set; }

        public int btBonus1
        {
            get;
            set;
        }
        public int btBonus1Value
        {
            get;
            set;
        }
        public int btBonus2
        {
            get;
            set;
        }
        public int btBonus2Value
        {
            get;
            set;
        }
        public int btBonus3
        {
            get;
            set;
        }
        public int btBonus3Value
        {
            get;
            set;
        }
        public int? zoneId { get; set; }

        public bool unlockedItems
        {
            get;
            set;
        }
        public string btProcType
        {
            get;
            set;
        }
        public string btChargeType
        {
            get;
            set;
        }
        public int characterClass { get; set; }
        public bool playerCrafted
        {
            get;
            set;
        }
    }
    public class BlackthornMarketSearch
    {
        public static List<DbInventoryItem> SearchMarket(BTPlayer player, MarketSearchDto search)
        {
            if (player == null)
            {
                return new List<DbInventoryItem>();
            }

            // Convert MarketSearchDto to MarketSearch.SearchData
            MarketSearch.SearchData searchData = new MarketSearch.SearchData
            {
                name = search.searchTerm ?? string.Empty,
                realm = player.Realm,
                slot = 0, // MarketSearchDto doesn't have slot, using default
                bonus1 = 0,
                bonus1Value = 0,
                bonus2 = 0,
                bonus2Value = 0,
                bonus3 = 0,
                bonus3Value = 0,
                proc = 0,
                armorType = 0,
                damageType = 0,
                levelMin = search.minLevel,
                levelMax = search.maxLevel,
                minQual = search.minQuality,
                priceMin = 0,
                priceMax = (uint)search.maxPrice,
                playerCrafted = search.playerCrafted ? (byte)1 : (byte)0,
                visual = 0,
                page = (byte)search.page,
                clientVersion = string.Empty,

                btObjectType = search.objectType,
                btItemType = search.itemType,
                btMinUtility = search.minUtility,

                btBonus1Type = search.btBonus1,
                btBonus1Value = search.btBonus1Value,

                btBonus2Type = search.btBonus2,
                btBonus2Value = search.btBonus2Value,

                btBonus3Type = search.btBonus3,
                btBonus3Value = search.btBonus3Value,
                btUsableOnly = search.useableOnly,
                btHandFilter = search.handFilter,
                btUseableInLeftHandOnly = search.useableInLeftHandOnly,
                btDamageType = search.typeDamage,
                characterClass = search.characterClass,
                btChargeType = search.btChargeType,
                btProcType = search.btProcType,
                isBtSearch = true
            };

            // Use MarketSearch.FindItems to get filtered results
            MarketSearch marketSearch = new MarketSearch(player);
            List<DbInventoryItem> items = marketSearch.FindItems(player, searchData);

            // Apply additional MarketSearchDto-specific filters
            IEnumerable<DbInventoryItem> filteredItems = items;

            /*
            // Filter by searchCriteria (objectType/itemType)
            if (search.searchCriteria != null && search.searchCriteria.Count > 0)
            {
                filteredItems = filteredItems.Where(item =>
                {
                    foreach (var criteria in search.searchCriteria)
                    {
                        bool objectTypeMatch = criteria.objectType == 0 || item.Object_Type == criteria.objectType;
                        bool itemTypeMatch = criteria.itemType == 0 || item.Item_Type == criteria.itemType;

                        // Handle special cases for bracers and rings
                        if (criteria.itemType != 0)
                        {
                            if (criteria.itemType == (int)eInventorySlot.LeftBracer || criteria.itemType == (int)eInventorySlot.RightBracer)
                            {
                                itemTypeMatch = item.Item_Type == (int)eInventorySlot.LeftBracer || item.Item_Type == (int)eInventorySlot.RightBracer;
                            }
                            else if (criteria.itemType == (int)eInventorySlot.LeftRing || criteria.itemType == (int)eInventorySlot.RightRing)
                            {
                                itemTypeMatch = item.Item_Type == (int)eInventorySlot.LeftRing || item.Item_Type == (int)eInventorySlot.RightRing;
                            }
                            else
                            {
                                itemTypeMatch = item.Item_Type == criteria.itemType;
                            }
                        }

                        if (objectTypeMatch && itemTypeMatch)
                        {
                            return true;
                        }
                    }
                    return false;
                });
            }
            else
            {
                // Use legacy single objectType/itemType search
                if (search.objectType != 0)
                {
                    filteredItems = filteredItems.Where(item => item.Object_Type == search.objectType);
                }
                if (search.itemType != 0)
                {
                    filteredItems = filteredItems.Where(item =>
                    {
                        if (search.itemType == (int)eInventorySlot.LeftBracer || search.itemType == (int)eInventorySlot.RightBracer)
                        {
                            return item.Item_Type == (int)eInventorySlot.LeftBracer || item.Item_Type == (int)eInventorySlot.RightBracer;
                        }
                        else if (search.itemType == (int)eInventorySlot.LeftRing || search.itemType == (int)eInventorySlot.RightRing)
                        {
                            return item.Item_Type == (int)eInventorySlot.LeftRing || item.Item_Type == (int)eInventorySlot.RightRing;
                        }
                        else
                        {
                            return item.Item_Type == search.itemType;
                        }
                    });
                }
            }

            // Filter by effects
            if (search.effects)
            {
                filteredItems = filteredItems.Where(item => item.Effect != 0);
            }

            // Filter by useableOnly
            if (search.useableOnly)
            {
                filteredItems = filteredItems.Where(item => GameServer.ServerRules.CheckAbilityToUseItem(player, item.Template));
            }

            // Apply sorting
            if (!string.IsNullOrEmpty(search.sortBy))
            {
                switch (search.sortBy.ToLower())
                {
                    case "name":
                        filteredItems = search.sortByDirection == "asc" 
                            ? filteredItems.OrderBy(a => a.Name) 
                            : filteredItems.OrderByDescending(a => a.Name);
                        break;
                    case "level":
                        filteredItems = search.sortByDirection == "asc" 
                            ? filteredItems.OrderBy(a => a.Level) 
                            : filteredItems.OrderByDescending(a => a.Level);
                        break;
                    case "price":
                        filteredItems = search.sortByDirection == "asc" 
                            ? filteredItems.OrderBy(a => a.SellPrice) 
                            : filteredItems.OrderByDescending(a => a.SellPrice);
                        break;
                    case "quality":
                        filteredItems = search.sortByDirection == "asc" 
                            ? filteredItems.OrderBy(a => a.Quality) 
                            : filteredItems.OrderByDescending(a => a.Quality);
                        break;
                }
            }
            */
            // Apply pagination
            const int maxPageSize = 100;
            int toSkip = (search.page - 1) * maxPageSize;
            List<DbInventoryItem> result = filteredItems.OrderByDescending(a => a.ListedTime).Skip(toSkip).Take(maxPageSize).ToList();

            return result;
        }
    }

}
