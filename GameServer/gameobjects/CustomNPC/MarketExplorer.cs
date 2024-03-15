using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using static DOL.GS.API.ApiHost;

namespace DOL.GS
{
    public class MarketExplorer : GameNPC, IGameInventoryObject
    {
		private static new readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public const string EXPLORER_ITEM_LIST = "MarketExplorerItems";

		public object LockObject()
		{
			return new object(); // not applicable for a Market Explorer
		}

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

			if (player.ActiveInventoryObject != null)
			{
				player.ActiveInventoryObject.RemoveObserver(player);
				player.ActiveInventoryObject = null;
			}

			if (ServerProperties.Properties.MARKET_ENABLE)
			{
				player.ActiveInventoryObject = this;
				player.Out.SendMarketExplorerWindow();
			}
			else
			{
				player.Out.SendMessage("Sorry, the market is not available at this time.", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
			}
            return true;
        }

		public virtual string GetOwner(GamePlayer player)
		{
			return player.InternalID;
		}

		public virtual Dictionary<int, DbInventoryItem> GetClientInventory(GamePlayer player)
		{
			return null; // we don't have any inventory
		}

		/// <summary>
		/// List of items in this objects inventory
		/// </summary>
		public virtual IList<DbInventoryItem> DBItems(GamePlayer player = null)
		{
			return MarketCache.Items;
		}

		/// <summary>
		/// First slot of the client window that shows this inventory
		/// </summary>
		public virtual int FirstClientSlot
		{
			get { return (int)eInventorySlot.MarketExplorerFirst; }
		}

		/// <summary>
		/// Last slot of the client window that shows this inventory
		/// </summary>
		public virtual int LastClientSlot
		{
			get { return (int)eInventorySlot.MarketExplorerFirst + 39; } // not really sure
		}

		/// <summary>
		/// First slot in the DB.
		/// </summary>
		public virtual int FirstDBSlot
		{
			get { return (int)eInventorySlot.Consignment_First; } // not used
		}

		/// <summary>
		/// Last slot in the DB.
		/// </summary>
		public virtual int LastDBSlot
		{
			get { return (int)eInventorySlot.Consignment_Last; } // not used
		}
		
		public eRealm GetRealmOfLot(ushort houseNumber)
		{
			if (houseNumber <= 1382)
			{
				return eRealm.Albion;
			}

			if (houseNumber <= 2573)
			{
				return eRealm.Midgard;
			}

			if (houseNumber <= 4398)
			{
				return eRealm.Hibernia;
			}

			return eRealm.None;
		}

		static Dictionary<eMarketSearchType, eObjectType> directMatches = new Dictionary<eMarketSearchType, eObjectType>()
		{
			{ eMarketSearchType.Cloth, eObjectType.Cloth },
            { eMarketSearchType.Leather, eObjectType.Leather },
            { eMarketSearchType.Studded, eObjectType.Studded },
            { eMarketSearchType.Chain, eObjectType.Chain },
            { eMarketSearchType.Reinforced, eObjectType.Reinforced },
            { eMarketSearchType.Plate, eObjectType.Plate },

        };

        public static  List<DbInventoryItem> SearchMarket(GamePlayer player, MarketSearchDto search)
        {

            eMarketSearchType searchType = eMarketSearchType.None;
            if (!string.IsNullOrEmpty(search.searchType))
            {
                searchType = (eMarketSearchType)Enum.Parse(typeof(eMarketSearchType), search.searchType, true);
            }

            List<DbInventoryItem> items = new List<DbInventoryItem>();
			foreach (DbInventoryItem item in MarketCache.Items.ToList())
			{
				if (!string.IsNullOrEmpty(search.searchTerm) && !item.Name.ToLower().Contains(search.searchTerm.ToLower()))
				{
					Console.WriteLine($"{item.Name} does not match term {search.searchTerm}");
					continue;
				}
				
				if (item.Quality < search.quality) continue;
				if (search.effects && item.Effect == 0) continue;
                if (search.useableOnly && !GameServer.ServerRules.CheckAbilityToUseItem(player, item.Template))
				{
					continue;
				}
                if (searchType != eMarketSearchType.None)
                {
					if (directMatches.ContainsKey(searchType))
					{
						if (item.Object_Type != (int)directMatches[searchType])
						{
                            Console.WriteLine($"{item.Name} {item.Object_Type} doesn't match {searchType} (directmatching)");
                            continue;
                        }
					}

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
                            if (item.Object_Type != (int)eObjectType.Axe  && item .Object_Type != (int)eObjectType.LeftAxe)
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
				Console.WriteLine($"{item.Name} matches :)");
				items.Add(item);

            }
			return items;
        }

		/// <summary>
		/// Search the MarketCache
		/// </summary>
		public virtual bool SearchInventory(GamePlayer player, MarketSearch.SearchData searchData)
		{
			MarketSearch marketSearch = new MarketSearch(player);

			// [
			//if (marketSearch.FindItemsInList(DBItems(), searchData).Where(
			//	item => item.OwnerLot != 0 && GetRealmOfLot(item.OwnerLot) == player.Realm) is List<DbInventoryItem> items)
			//	{
			if (marketSearch.FindItemsInList(DBItems(), searchData) is List<DbInventoryItem> items)
			{
				
				int maxPerPage = 20;
				byte maxPages = (byte)(Math.Ceiling((double)items.Count / (double)maxPerPage) - 1);
				int first = (searchData.page) * maxPerPage;
				int last = first + maxPerPage;
				List<DbInventoryItem> list = new List<DbInventoryItem>();
				int index = 0;
				
				foreach (DbInventoryItem item in items)
				{
					if (index >= first && index <= last)
                    {
						if (GetRealmOfLot(item.OwnerLot) != player.Realm)
                        {
							if (ServerProperties.Properties.MARKET_ENABLE_LOG)
							{
								log.DebugFormat("Not adding item '{0}' to the return search since its from different realm.", item.Name);
							}
							
						} else
                        {
							list.Add(item);
						}
						
					} 
						
					index++;
				}

				if (ServerProperties.Properties.MARKET_ENABLE_LOG)
				{
					log.DebugFormat("Current list find size is '{0}'.", list.Count);
				}
				
				if ((int)searchData.page == 0)
				{
					player.Out.SendMessage("Items returned: " + items.Count + ".", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				}

				if (items.Count == 0)	// No items returned, let the client know
				{
					player.Out.SendMarketExplorerWindow(list, 0, 0);
				}
				else if ((int)searchData.page <= (int)maxPages)	//Don't let us tell the client about any more than the max pages
				{
					player.Out.SendMessage("Moving to page " + ((int)(searchData.page + 1)) + ".", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
					player.Out.SendMarketExplorerWindow(list, searchData.page, maxPages);
				}

				// Save the last search list in case we buy an item from it
				player.TempProperties.SetProperty(EXPLORER_ITEM_LIST, list);
			} else
            {
				if (ServerProperties.Properties.MARKET_ENABLE_LOG)
				{
					log.DebugFormat("There is something wrong with the returned search ...");
				}
            }


			return true;
		}

		/// <summary>
		/// Is this a move request for a market explorer
		/// </summary>
		/// <param name="player"></param>
		/// <param name="fromClientSlot"></param>
		/// <param name="toClientSlot"></param>
		/// <returns></returns>
		public virtual bool CanHandleMove(GamePlayer player, ushort fromClientSlot, ushort toClientSlot)
		{
			if (player == null || player.ActiveInventoryObject != this)
				return false;

			bool canHandle = false;

			if (fromClientSlot >= FirstClientSlot && toClientSlot >= (int)eInventorySlot.FirstBackpack && toClientSlot <= (ushort)eInventorySlot.LastBackpack)
			{
				// buy request
				canHandle = true;
			}

			return canHandle;
		}

		/// <summary>
		/// Move Item from MarketExplorer
		/// </summary>
		public virtual bool MoveItem(GamePlayer player, ushort fromClientSlot, ushort toClientSlot, ushort count)
		{
			// this move represents a buy item request
			if (fromClientSlot >= (ushort)eInventorySlot.MarketExplorerFirst && 
				toClientSlot >= (ushort)eInventorySlot.FirstBackpack && 
				toClientSlot <= (ushort)eInventorySlot.LastBackpack &&
				player.ActiveInventoryObject == this)
			{
				var list = player.TempProperties.GetProperty<List<DbInventoryItem>>(EXPLORER_ITEM_LIST, null);
				if (list == null)
				{
					return false;
				}

				int itemSlot = fromClientSlot - (int)eInventorySlot.MarketExplorerFirst;

				DbInventoryItem item = list[itemSlot];

				BuyItem(item, player);
				return true;
			}

			return false;
		}

		/// <summary>
		/// Add an item to this object
		/// </summary>
		public virtual bool OnAddItem(GamePlayer player, DbInventoryItem item)
		{
			return true;
		}

		/// <summary>
		/// Not applicable
		/// </summary>
		public virtual bool SetSellPrice(GamePlayer player, ushort clientSlot, uint price)
		{
			return true;
		}

		/// <summary>
		/// Remove an item from this object
		/// </summary>
		public virtual bool OnRemoveItem(GamePlayer player, DbInventoryItem item)
		{
			return true;
		}

		public virtual void BuyItem(DbInventoryItem item, GamePlayer player)
        {
			GameConsignmentMerchant cm = HouseMgr.GetConsignmentByHouseNumber((int)item.OwnerLot);

			if (cm == null)
			{
				player.Out.SendMessage("I can't find the consigmnent merchant for this item!", eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
				log.ErrorFormat("ME: Error finding consignment merchant for lot {0}; {1}:{2} trying to buy {3}", item.OwnerLot, player.Name, player.Client.Account.Name, item.Name);
				return;
			}

			if (player.ActiveInventoryObject != null)
			{
				player.ActiveInventoryObject.RemoveObserver(player);
			}

			player.ActiveInventoryObject = cm; // activate the target con merchant
			player.Out.SendInventoryItemsUpdate(cm.GetClientInventory(player), eInventoryWindowType.ConsignmentViewer);
			cm.AddObserver(player);
		}

		public virtual void AddObserver(GamePlayer player)
		{
			// not applicable
		}

		public virtual void RemoveObserver(GamePlayer player)
		{
			// not applicable
		}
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
    }
}
