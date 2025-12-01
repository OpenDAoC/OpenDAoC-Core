using DOL.Database;
using DOL.GS;
using System.Collections.Generic;
using System;
using System.Linq;

namespace DOL.GS
{
    public class ItemSearchCriteria
    {
        public int objectType { get; set; }
        public int itemType { get; set; }
    }

    public class MarketSearchDto
    {
        public string searchTerm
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
        public int itemType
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
        public int quality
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
    }
    public class BlackthornMarketSearch
    {
        public static List<DbInventoryItem> SearchMarket(GamePlayer player, MarketSearchDto search)
        {
            return new List<DbInventoryItem>();
            /*
            eMarketSearchType searchType = eMarketSearchType.None;
            if (!string.IsNullOrEmpty(search.searchType))
            {
                searchType = (eMarketSearchType)Enum.Parse(typeof(eMarketSearchType), search.searchType, true);
            }

            List<DbInventoryItem> items = new List<DbInventoryItem>();
            if (player == null)
            {
                return items;
            }
            const int maxPageSize = 100;
            int toSkip = (search.page - 1) * 100;

            List<DbInventoryItem> marketItems = null;
            Console.WriteLine($"Sorting by {search.sortBy} - {MarketCache.Items.Count} marketitems");
            switch (search.sortBy)
            {
                case "name":
                    if (search.sortByDirection == "asc")
                    {
                        marketItems = MarketCache.Items.OrderBy(a => a.Name).ToList();
                    }
                    else
                    {
                        marketItems = MarketCache.Items.OrderByDescending(a => a.Name).ToList();
                    }
                    break;
                case "level":
                    if (search.sortByDirection == "asc")
                    {
                        marketItems = MarketCache.Items.OrderBy(a => a.Level).ToList();
                    }
                    else
                    {
                        marketItems = MarketCache.Items.OrderByDescending(a => a.Level).ToList();
                    }
                    break;
                default:
                    marketItems = MarketCache.Items.ToList();
                    break;
            }
            int added = 0;
            foreach (DbInventoryItem item in marketItems)
            {
                if (!string.IsNullOrEmpty(search.searchTerm) && !item.Name.ToLower().Contains(search.searchTerm.ToLower()))
                {
                    Console.WriteLine($"{item.Name} does not match term {search.searchTerm}");
                    continue;
                }
                if (item.Realm > 0 && item.Realm != (int)player.Realm) continue;
                
                // Check itemType/objectType criteria
                bool matchesCriteria = true;
                if (search.searchCriteria != null && search.searchCriteria.Count > 0)
                {
                    // Use new multi-criteria search
                    matchesCriteria = false;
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
                            matchesCriteria = true;
                            break;
                        }
                    }
                }
                else
                {
                    // Use legacy single objectType/itemType search for backward compatibility
                    if (search.objectType != 0 && item.Object_Type != search.objectType) matchesCriteria = false;
                    if (search.itemType != 0 && item.Item_Type != search.itemType) matchesCriteria = false;
                    if (search.itemType != 0)
                    {
                        if (search.itemType == (int)eInventorySlot.LeftBracer || search.itemType == (int)eInventorySlot.RightBracer)
                        {
                            if (item.Item_Type != (int)eInventorySlot.LeftBracer && item.Item_Type != (int)eInventorySlot.RightBracer)
                            {
                                matchesCriteria = false;
                            }
                        }
                        if (search.itemType == (int)eInventorySlot.LeftRing || search.itemType == (int)eInventorySlot.RightRing)
                        {
                            if (item.Item_Type != (int)eInventorySlot.LeftRing && item.Item_Type != (int)eInventorySlot.RightRing)
                            {
                                matchesCriteria = false;
                            }
                        }
                    }
                }
                
                if (!matchesCriteria) continue;
                
                if (search.minLevel > 0 && item.Level < search.minLevel) continue;
                if (search.maxLevel > 0 && item.Level > search.maxLevel) continue;
                if (search.maxPrice > 0 && item.SellPrice > search.maxPrice) continue;

                if (item.Quality < search.quality) continue;
                if (search.effects && item.Effect == 0) continue;
                if (search.useableOnly && !GameServer.ServerRules.CheckAbilityToUseItem(player, item.Template))
                {
                    Console.WriteLine($"Can't use {item.Template.Name}");
                    continue;
                }
                if (searchType != eMarketSearchType.None)
                {

                    switch (searchType)
                    {
                        case eMarketSearchType.AllWeapons:
                            if (item.Object_Type < (int)eObjectType._FirstWeapon)
                            {
                                Console.WriteLine($"{item.Name} {item.Object_Type} doesn't match weapon");
                                continue;
                            }
                            if (item.Object_Type > (int)eObjectType._LastWeapon)
                            {
                                Console.WriteLine($"{item.Name} {item.Object_Type} doesn't match weapon");
                                continue;
                            }
                            break;

                        case eMarketSearchType.Swords:
                            if (item.Object_Type != (int)eObjectType.Sword)
                            {
                                Console.WriteLine($"{item.Name} {item.Object_Type} doesn't match sword");
                                continue;
                            }
                            break;
                        case eMarketSearchType.Axes:
                            if (item.Object_Type != (int)eObjectType.Axe && item.Object_Type != (int)eObjectType.LeftAxe)
                            {
                                Console.WriteLine($"{item.Name} {item.Object_Type} doesn't match sword");
                                continue;
                            }
                            break;
                        case eMarketSearchType.Hammers:
                            if (item.Object_Type != (int)eObjectType.Hammer)
                            {
                                Console.WriteLine($"{item.Name} {item.Object_Type} doesn't match sword");
                                continue;
                            }
                            break;
                        case eMarketSearchType.AllArmor:
                            if (item.Object_Type < (int)eObjectType._FirstArmor)
                            {
                                Console.WriteLine($"{item.Name} {item.Object_Type} doesn't match armor");
                                continue;
                            }
                            if (item.Object_Type > (int)eObjectType._LastArmor)
                            {
                                Console.WriteLine($"{item.Name} {item.Object_Type} doesn't match armor");
                                continue;
                            }
                            break;
                    }
                }
                added += 1;
                //toSkip = 0
                //added = 1
                if (added > toSkip)
                {
                    items.Add(item);
                    if (items.Count >= maxPageSize) break;
                }
            }
            return items;*/
        }
    }

}