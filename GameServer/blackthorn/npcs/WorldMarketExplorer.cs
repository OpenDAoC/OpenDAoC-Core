using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public class WorldMarketExplorer : GameNPC, IGameInventoryObject
    {
		private static new readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);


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
					// Petrius custom change for Atlas freeshard
					// we will control the return conditions within this loop
					// and remove the where condition from the if above
					if (index >= first && index <= last)
                    {
						if (item.Realm != (int)player.Realm && item.Realm != 0)
                        {
							if (ServerProperties.Properties.MARKET_ENABLE_LOG)
							{
								log.DebugFormat("Not adding item '{0}' to the return search since its from different realm ({1}).", item.Name, item.Realm);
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
				player.TempProperties.SetProperty(MarketExplorer.EXPLORER_ITEM_LIST, list);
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
		/// <param name="player"></param>
		/// <param name="fromClientSlot"></param>
		/// <param name="toClientSlot"></param>
		/// <returns></returns>
		public virtual bool MoveItem(GamePlayer player, ushort fromClientSlot, ushort toClientSlot, ushort count)
		{
			// this move represents a buy item request
			if (fromClientSlot >= (ushort)eInventorySlot.MarketExplorerFirst && 
				toClientSlot >= (ushort)eInventorySlot.FirstBackpack && 
				toClientSlot <= (ushort)eInventorySlot.LastBackpack &&
				player.ActiveInventoryObject == this)
			{
				var list = player.TempProperties.GetProperty<List<DbInventoryItem>>(MarketExplorer.EXPLORER_ITEM_LIST, null);
				if (list == null)
				{
					return false;
				}
				Console.WriteLine($"fromClientSlot: {fromClientSlot} toClientSlot: {toClientSlot}");
				foreach (var ee in list) {
					Console.WriteLine(ee.Name);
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
			return false;
		}

		/// <summary>
		/// Not applicable
		/// </summary>
		public virtual bool SetSellPrice(GamePlayer player, ushort clientSlot, uint price)
		{
			return false;
		}

		/// <summary>
		/// Remove an item from this object
		/// </summary>
		public virtual bool OnRemoveItem(GamePlayer player, DbInventoryItem item)
		{
			return false;
		}

        public const string CONSIGNMENT_BUY_ITEM = "WorldConsignmentBuyItem";
        public virtual void BuyItem(DbInventoryItem item, GamePlayer player)
        {
            //GameConsignmentMerchant cm = HouseMgr.GetConsignmentByHouseNumber((int)item.OwnerLot);


			if (item == null) {
				Console.WriteLine("called BuyItem on null item");
			} else {
				Console.WriteLine("called BuyItem on valid item " + item.Name);

			}
            player.TempProperties.SetProperty(CONSIGNMENT_BUY_ITEM, item);
            string buyText = "Do you want to buy this item?";
            OnBuyItem(player, true);
            //player.Out.SendCustomDialog(buyText, new CustomDialogResponse(BuyResponse));
			/*

            WorldConsignmentMerchant cm = WorldMgr.GetNPCsByType(typeof(WorldConsignmentMerchant), this.Realm).FirstOrDefault() as WorldConsignmentMerchant;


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
			cm.AddObserver(player);*/
		}

        protected virtual void BuyResponse(GamePlayer player, byte response)
        {
            if (response != 0x01)
            {
                player.TempProperties.RemoveProperty(CONSIGNMENT_BUY_ITEM);
                return;
            }

            OnBuyItem(player, true);
        }

        protected virtual void OnBuyItem(GamePlayer player, bool usingMarketExplorer = false)
        {
            DbInventoryItem item = player.TempProperties.GetProperty<DbInventoryItem>(CONSIGNMENT_BUY_ITEM);
            player.TempProperties.RemoveProperty(CONSIGNMENT_BUY_ITEM);

            lock (LockObject())
            {

				Console.WriteLine("hehehe");

                if (item == null)
                {
                    ChatUtil.SendErrorMessage(player, "I can't find the item you want to purchase!!!");
					log.ErrorFormat("WORLDCM: {0}:{1} tried to purchase an item from worldcm the item does not exist.", player.Name, player.Client.Account);

                    return;
                }

				//quicly search marketcache for the item to make sure it exists
				if (!MarketCache.HasItem(item)) {
					
                    ChatUtil.SendErrorMessage(player, "This item has already sold");
					log.ErrorFormat("{0}:{1} {2} tried to purchase an item which has already sold.", player.Name, player.Client.Account, item.Id_nb);

                    return;
				}
				eInventorySlot fromSlot = (eInventorySlot)item.SlotPosition;
				Console.WriteLine($"aaaFromslottt {fromSlot}");
                int sellPrice = item.SellPrice;
                int purchasePrice = sellPrice;

				/*
                if (usingMarketExplorer && ServerProperties.Properties.MARKET_FEE_PERCENT > 0)
                {
                    purchasePrice += ((purchasePrice * ServerProperties.Properties.MARKET_FEE_PERCENT) / 100);
                }*/

                lock (player.Inventory)
                {
                    if (purchasePrice <= 0)
                    {
                        ChatUtil.SendErrorMessage(player, "This item can't be purchased!");
                        log.ErrorFormat("{0}:{1} tried to purchase {2} for consignment merchant on lot {3} and purchasePrice was {4}.", player.Name, player.Client.Account, item.Name, HouseNumber, purchasePrice);
                        return;
                    }

           
                    if (player.GetCurrentMoney() < purchasePrice)
                    {
                        ChatUtil.SendSystemMessage(player, "GameMerchant.OnPlayerBuy.YouNeed", Money.GetString(purchasePrice));
                        return;
                    }
                    

                    eInventorySlot toClientSlot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                    if (toClientSlot == eInventorySlot.Invalid)
                    {
                        ChatUtil.SendSystemMessage(player, "GameMerchant.OnPlayerBuy.NotInventorySpace", null);
                        return;
                    }

             
                    if (player.RemoveMoney(purchasePrice))
                    {
                        InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, purchasePrice);
                        ChatUtil.SendMerchantMessage(player, "GameMerchant.OnPlayerBuy.Bought", item.GetName(1, false), Money.GetString(purchasePrice));
                    }
                    else
                    {
                        return;
                    }

					Console.WriteLine($"giving money to {item.OwnerID}");

                    WorldConsignmentMerchant.IncrementMoney(item.OwnerID.Replace($"-{WorldConsignmentMerchant.DBKey}", ""), sellPrice);

                    if (ServerProperties.Properties.MARKET_ENABLE_LOG)
                    {
                        log.DebugFormat("WORLD_CM: {0}:{1} purchased '{2}' for {3} from consignment merchant on lot {4}.", player.Name, player.Client.Account.Name, item.Name, purchasePrice, HouseNumber);
                    }

					WorldConsignmentMerchant cm = WorldMgr.GetNPCsByType(typeof(WorldConsignmentMerchant), this.Realm).FirstOrDefault() as WorldConsignmentMerchant;
					cm.MoveSoldItem(player, item, toClientSlot);

//cm.MoveItemFromObject(player, fromSlot, toClientSlot);

                    // NotifyObservers(player, this.MoveItemFromObject(player, fromClientSlot, toClientSlot));
                }
            }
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
}
