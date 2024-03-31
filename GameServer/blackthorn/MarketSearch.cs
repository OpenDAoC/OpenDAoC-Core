
using DOL.Database;
using DOL.GS;
using System.Collections.Generic;
using System;
using System.Linq;

namespace DOL.GS
{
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
            Console.WriteLine($"Sorting by {search.sortBy}");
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
                if (search.objectType != 0 && item.Object_Type != search.objectType) continue;
                if (search.minLevel > 0 && item.Level < search.minLevel) continue;
                if (search.maxLevel > 0 && item.Level > search.maxLevel) continue;
                if (search.maxPrice > 0 && item.SellPrice > search.maxPrice) continue;


                if (search.itemType != 0 && item.Item_Type != search.itemType) continue;
                if (search.itemType != 0)
                {
                    if (search.itemType == (int)eInventorySlot.LeftBracer || search.itemType == (int)eInventorySlot.RightBracer)
                    {
                        if (item.Item_Type != (int)eInventorySlot.LeftBracer && item.Item_Type != (int)eInventorySlot.RightBracer)
                        {
                            continue;
                        }
                    }
                    if (search.itemType == (int)eInventorySlot.LeftRing || search.itemType == (int)eInventorySlot.RightRing)
                    {
                        if (item.Item_Type != (int)eInventorySlot.LeftRing && item.Item_Type != (int)eInventorySlot.RightRing)
                        {
                            continue;
                        }
                    }
                }
                Console.WriteLine($"Checking {item.Name}");
                if (item.Quality < search.quality) continue;
                if (search.effects && item.Effect == 0) continue;
                Console.WriteLine($"Checking if can use {item.Name}");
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
            return items;
        }
    }

}