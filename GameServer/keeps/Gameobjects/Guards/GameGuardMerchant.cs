using System;
using System.Collections;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.Language;

namespace DOL.GS
{
	/// <summary>
	/// Represents an in-game merchant
	/// </summary>
	public class GameGuardMerchant : GameKeepGuard
	{
		#region GetExamineMessages / Interact

		/// <summary>
		/// Adds messages to ArrayList which are sent when object is targeted
		/// </summary>
		/// <param name="player">GamePlayer that is examining this object</param>
		/// <returns>list with string messages</returns>
		public override IList GetExamineMessages(GamePlayer player)
		{
			IList list = base.GetExamineMessages(player);
			list.RemoveAt(list.Count - 1);
			list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language,
				"GameMerchant.GetExamineMessages.YouExamine",
				GetName(0, false, player.Client.Account.Language, this),
				GetPronoun(0, true, player.Client.Account.Language),
				GetAggroLevelString(player, false)));
			list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language,
				"GameMerchant.GetExamineMessages.RightClick"));
			return list;
		}

		/// <summary>
		/// Called when a player right clicks on the merchant
		/// </summary>
		/// <param name="player">Player that interacted with the merchant</param>
		/// <returns>True if succeeded</returns>
		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;
			if (player.Realm != Realm && player.Client.Account.PrivLevel == 1) return false;
			
			TurnTo(player, 10000);
			SendMerchantWindow(player);
			return true;
		}

		/// <summary>
		/// send the merchants item offer window to a player
		/// </summary>
		/// <param name="player"></param>
		public virtual void SendMerchantWindow(GamePlayer player)
		{
			player.Out.SendMerchantWindow(m_tradeItems, eMerchantWindowType.Normal);
		}

		#endregion

		#region Items List

		/// <summary>
		/// Items available for sale
		/// </summary>
		protected MerchantTradeItems m_tradeItems;

		/// <summary>
		/// Gets the items available from this merchant
		/// </summary>
		public MerchantTradeItems TradeItems
		{
			get { return m_tradeItems; }
			set { m_tradeItems = value; }
		}

		#endregion

		#region Buy / Sell / Apparaise

		/// <summary>
		/// Called when a player buys an item
		/// </summary>
		/// <param name="player">The player making the purchase</param>
		/// <param name="item_slot">slot of the item to be bought</param>
		/// <param name="number">Number to be bought</param>
		/// <returns>true if buying is allowed, false if buying should be prevented</returns>
		public virtual void OnPlayerBuy(GamePlayer player, int item_slot, int number)
		{
			//Get the template
			int pagenumber = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
			int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;

			DbItemTemplate template = this.TradeItems.GetItem(pagenumber, (eMerchantWindowSlot) slotnumber);
			if (template == null) return;

			//Calculate the amout of items
			int amountToBuy = number;
			if (template.PackSize > 0)
				amountToBuy *= template.PackSize;

			if (amountToBuy <= 0) return;

			//Calculate the value of items
			long totalValue = number * template.Price;

			lock (player.Inventory.Lock)
			{

				if (player.GetCurrentMoney() < totalValue)
				{
					player.Out.SendMessage(
						LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.YouNeed",
							Money.GetString(totalValue)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}

				if (!this.IsWithinRadius(player, GS.ServerProperties.Properties.WORLD_PICKUP_DISTANCE)) // tested
				{
					player.Out.SendMessage(
						LanguageMgr.GetTranslation(player.Client.Account.Language,
							"GameMerchant.OnPlayerSell.TooFarAway", GetName(0, true)), eChatType.CT_Merchant,
						eChatLoc.CL_SystemWindow);
					return;
				}

				if (!player.Inventory.AddTemplate(GameInventoryItem.Create(template), amountToBuy,
					    eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					player.Out.SendMessage(
						LanguageMgr.GetTranslation(player.Client.Account.Language,
							"GameMerchant.OnPlayerBuy.NotInventorySpace"), eChatType.CT_System,
						eChatLoc.CL_SystemWindow);
					return;
				}

				InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, template, amountToBuy);
				//Generate the buy message
				string message;
				if (amountToBuy > 1)
					message = LanguageMgr.GetTranslation(player.Client.Account.Language,
						"GameMerchant.OnPlayerBuy.BoughtPieces", amountToBuy, template.GetName(1, false),
						Money.GetString(totalValue));
				else
					message = LanguageMgr.GetTranslation(player.Client.Account.Language,
						"GameMerchant.OnPlayerBuy.Bought", template.GetName(1, false), Money.GetString(totalValue));

				// Check if player has enough money and subtract the money
				if (!player.RemoveMoney(EMoneySink.MerchantPurchase, new global::DOL.GS.Services.MoneyContext("Item", template.Id_nb, template.Name, amountToBuy), totalValue, message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow))
				{
					throw new Exception("Money amount changed while adding items.");
				}

				InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, totalValue);
			}
		}

		public virtual void OnPlayerBuy(GamePlayer player, int item_slot, int pagenumber, int number)
		{
			//Get the template
			int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;

			DbItemTemplate template = this.TradeItems.GetItem(pagenumber, (eMerchantWindowSlot) slotnumber);
			if (template == null) return;

			//Calculate the amout of items
			int amountToBuy = number;
			if (template.PackSize > 0)
				amountToBuy *= template.PackSize;

			if (amountToBuy <= 0) return;

			//Calculate the value of items
			long totalValue = number * template.Price;

			CompletePurchase(player: player, template: template, amountToBuy: amountToBuy, totalValue: totalValue);
		}

		/// <summary>
		/// Buys an exact number of items rather than whole packs, charging the per-item price.
		/// </summary>
		public virtual void OnPlayerBuyUnits(GamePlayer player, int item_slot, int pagenumber, int count)
		{
			if (count <= 0) return;

			int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
			DbItemTemplate template = this.TradeItems.GetItem(pagenumber, (eMerchantWindowSlot) slotnumber);
			if (template == null) return;

			CompletePurchase(player: player, template: template, amountToBuy: count, totalValue: count * template.UnitPrice);
		}

		private void CompletePurchase(GamePlayer player, DbItemTemplate template, int amountToBuy, long totalValue)
		{
			lock (player.Inventory.Lock)
			{

				if (player.GetCurrentMoney() < totalValue)
				{
					player.Out.SendMessage(
						LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.YouNeed",
							Money.GetString(totalValue)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}

				if (!this.IsWithinRadius(player, GS.ServerProperties.Properties.WORLD_PICKUP_DISTANCE)) // tested
				{
					player.Out.SendMessage(
						LanguageMgr.GetTranslation(player.Client.Account.Language,
							"GameMerchant.OnPlayerSell.TooFarAway", GetName(0, true)), eChatType.CT_Merchant,
						eChatLoc.CL_SystemWindow);
					return;
				}

				if (!player.Inventory.AddTemplate(GameInventoryItem.Create(template), amountToBuy,
					    eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					player.Out.SendMessage(
						LanguageMgr.GetTranslation(player.Client.Account.Language,
							"GameMerchant.OnPlayerBuy.NotInventorySpace"), eChatType.CT_System,
						eChatLoc.CL_SystemWindow);
					return;
				}

				InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, template, amountToBuy);
				//Generate the buy message
				string message;
				if (amountToBuy > 1)
					message = LanguageMgr.GetTranslation(player.Client.Account.Language,
						"GameMerchant.OnPlayerBuy.BoughtPieces", amountToBuy, template.GetName(1, false),
						Money.GetString(totalValue));
				else
					message = LanguageMgr.GetTranslation(player.Client.Account.Language,
						"GameMerchant.OnPlayerBuy.Bought", template.GetName(1, false), Money.GetString(totalValue));

				// Check if player has enough money and subtract the money
				if (!player.RemoveMoney(EMoneySink.MerchantPurchase, new global::DOL.GS.Services.MoneyContext("Item", template.Id_nb, template.Name, amountToBuy), totalValue, message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow))
				{
					throw new Exception("Money amount changed while adding items.");
				}

				InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, totalValue);
			}
		}


		/// <summary>
		/// Called when a player buys an item
		/// </summary>
		/// <param name="player">The player making the purchase</param>
		/// <param name="item_slot">slot of the item to be bought</param>
		/// <param name="number">Number to be bought</param>
		/// <param name="TradeItems"></param>
		/// <returns>true if buying is allowed, false if buying should be prevented</returns>
		public static void OnPlayerBuy(GamePlayer player, int item_slot, int number, MerchantTradeItems TradeItems)
		{
			//Get the template
			int pagenumber = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
			int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;

			DbItemTemplate template = TradeItems.GetItem(pagenumber, (eMerchantWindowSlot) slotnumber);
			if (template == null) return;

			//Calculate the amout of items
			int amountToBuy = number;
			if (template.PackSize > 0)
				amountToBuy *= template.PackSize;

			if (amountToBuy <= 0) return;

			//Calculate the value of items
			long totalValue = number * template.Price;

			lock (player.Inventory.Lock)
			{

				if (player.GetCurrentMoney() < totalValue)
				{
					player.Out.SendMessage(
						LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.YouNeed",
							Money.GetString(totalValue)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}

				if (!player.Inventory.AddTemplate(GameInventoryItem.Create(template), amountToBuy,
					    eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					player.Out.SendMessage(
						LanguageMgr.GetTranslation(player.Client.Account.Language,
							"GameMerchant.OnPlayerBuy.NotInventorySpace"), eChatType.CT_System,
						eChatLoc.CL_SystemWindow);
					return;
				}

				InventoryLogging.LogInventoryAction("(TRADEITEMS;" + TradeItems.ItemsListID + ")", player,
					eInventoryActionType.Merchant, template, amountToBuy);
				//Generate the buy message
				string message;
				if (amountToBuy > 1)
					message = LanguageMgr.GetTranslation(player.Client.Account.Language,
						"GameMerchant.OnPlayerBuy.BoughtPieces", amountToBuy, template.GetName(1, false),
						Money.GetString(totalValue));
				else
					message = LanguageMgr.GetTranslation(player.Client.Account.Language,
						"GameMerchant.OnPlayerBuy.Bought", template.GetName(1, false), Money.GetString(totalValue));

				// Check if player has enough money and subtract the money
				if (!player.RemoveMoney(EMoneySink.MerchantPurchase, new global::DOL.GS.Services.MoneyContext("Item", template.Id_nb, template.Name, amountToBuy), totalValue, message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow))
				{
					throw new Exception("Money amount changed while adding items.");
				}

				InventoryLogging.LogInventoryAction(player, "(TRADEITEMS;" + TradeItems.ItemsListID + ")",
					eInventoryActionType.Merchant, totalValue);
			}
		}

		/// <summary>
		/// Called when a player sells something
		/// </summary>
		/// <param name="player">Player making the sale</param>
		/// <param name="item">The DbInventoryItem to be sold</param>
		/// <returns>true if selling is allowed, false if it should be prevented</returns>
		public virtual void OnPlayerSell(GamePlayer player, DbInventoryItem item)
		{
			if (item == null || player == null) return;
			if (ItemLock.IsBlocked(player, item, "sold"))
				return;
			if (!item.IsDropable)
			{
				player.Out.SendMessage(
					LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerSell.CantBeSold"),
					eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!this.IsWithinRadius(player, GS.ServerProperties.Properties.WORLD_PICKUP_DISTANCE)) // tested
			{
				player.Out.SendMessage(
					LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerSell.TooFarAway",
						GetName(0, true)), eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
				return;
			}

			long itemValue = OnPlayerAppraise(player, item, true);

			if (itemValue == 0)
			{
				player.Out.SendMessage(
					LanguageMgr.GetTranslation(player.Client.Account.Language,
						"GameMerchant.OnPlayerSell.IsntInterested", GetName(0, true), item.GetName(0, false)),
					eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
				return;
			}

			if (player.Inventory.RemoveItem(item))
			{
				string message = LanguageMgr.GetTranslation(player.Client.Account.Language,
					"GameMerchant.OnPlayerSell.GivesYou", GetName(0, true), Money.GetString(itemValue),
					item.GetName(0, false));
				player.AddMoney(EMoneySource.SellItem, new DOL.GS.Services.EconomyRewardSource(item.Id_nb, item.Name),
                    itemValue, message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
				
				// Mark item as deleted in database
				QualityAssessmentService.MarkItemAsDeleted(item);

				InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template,
					item.Count);
				InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, itemValue);
				return;
			}
			else
				player.Out.SendMessage(
					LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerSell.CantBeSold"),
					eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
		}

		/// <summary>
		/// Called to appraise the value of an item
		/// </summary>
		/// <param name="player">The player whose item needs appraising</param>
		/// <param name="item">The item to be appraised</param>
		/// <param name="silent"></param>
		/// <returns>The price this merchant will pay for the offered items</returns>
		public virtual long OnPlayerAppraise(GamePlayer player, DbInventoryItem item, bool silent)
		{
			if (item == null)
				return 0;

			int itemCount = Math.Max(1, item.Count);
			int packSize = Math.Max(1, item.PackSize);

			long val = item.Price * itemCount / packSize * ServerProperties.Properties.ITEM_SELL_RATIO / 100;

			if (item.Price == 1 && val == 0)
				val = item.Price * itemCount / packSize;

			if (!item.IsDropable)
			{
				val = 0;
			}

			if (!silent)
			{
				string message;
				if (val == 0)
				{
					message = LanguageMgr.GetTranslation(player.Client.Account.Language,
						"GameMerchant.OnPlayerSell.IsntInterested", GetName(0, true), item.GetName(0, false));
				}
				else
				{
					message = LanguageMgr.GetTranslation(player.Client.Account.Language,
						"GameMerchant.OnPlayerAppraise.Offers", GetName(0, true), Money.GetString(val),
						item.GetName(0, false));
				}

				player.Out.SendMessage(message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
			}

			return val;
		}

		#endregion

		#region NPCTemplate

		public override void LoadTemplate(INpcTemplate template, bool forceRefresh = false)
        {
			base.LoadTemplate(template);

			if (template != null && string.IsNullOrEmpty(template.ItemsListTemplateID) == false)
			{
				TradeItems = new MerchantTradeItems(template.ItemsListTemplateID);
			}
		}

		#endregion NPCTemplate

		#region Database

		/// <summary>
		/// Loads a merchant from the DB
		/// </summary>
		/// <param name="merchantobject">The merchant DB object</param>
		public override void LoadFromDatabase(DataObject merchantobject)
		{
			base.LoadFromDatabase(merchantobject);
			if (!(merchantobject is DbMob)) return;
			DbMob merchant = (DbMob) merchantobject;
			if (merchant.ItemsListTemplateID != null && merchant.ItemsListTemplateID.Length > 0)
				m_tradeItems = new MerchantTradeItems(merchant.ItemsListTemplateID);
		}

		/// <summary>
		/// Saves a merchant into the DB
		/// </summary>
		public override void SaveIntoDatabase()
		{
			DbMob merchant = null;
			if (InternalID != null)
				merchant = GameServer.Database.FindObjectByKey<DbMob>(InternalID);
			if (merchant == null)
				merchant = new DbMob();

			merchant.Name = Name;
			merchant.Guild = GuildName;
			merchant.X = X;
			merchant.Y = Y;
			merchant.Z = Z;
			merchant.Heading = Heading;
			merchant.Speed = MaxSpeedBase;
			merchant.Region = CurrentRegionID;
			merchant.Realm = (byte) Realm;
			merchant.RoamingRange = RoamingRange;
			merchant.Model = Model;
			merchant.Size = Size;
			merchant.Level = Level;
			merchant.Gender = (byte) Gender;
			merchant.Flags = (uint) Flags;
			merchant.PathID = PathID;
			merchant.PackageID = PackageID;
			merchant.OwnerID = OwnerID;

			IOldAggressiveBrain aggroBrain = Brain as IOldAggressiveBrain;
			if (aggroBrain != null)
			{
				merchant.AggroLevel = aggroBrain.AggroLevel;
				merchant.AggroRange = aggroBrain.AggroRange;
			}

			merchant.ClassType = this.GetType().ToString();
			merchant.EquipmentTemplateID = EquipmentTemplateID;
			if (m_tradeItems == null)
			{
				merchant.ItemsListTemplateID = null;
			}
			else
			{
				merchant.ItemsListTemplateID = m_tradeItems.ItemsListID;
			}

			if (InternalID == null)
			{
				GameServer.Database.AddObject(merchant);
				InternalID = merchant.ObjectId;
			}
			else
			{
				GameServer.Database.SaveObject(merchant);
			}
		}

		/// <summary>
		/// Deletes a merchant from the DB
		/// </summary>
		public override void DeleteFromDatabase()
		{
			if (InternalID != null)
			{
				DbMob merchant = GameServer.Database.FindObjectByKey<DbMob>(InternalID);
				if (merchant != null)
					GameServer.Database.DeleteObject(merchant);
			}

			InternalID = null;
		}

		#endregion
	}

	/* 
 * Author:   Avithan 
 * Date:   22.12.2005 
 * Bounty merchant 
 */
	public abstract class GameItemCurrencyGuardMerchant : GameGuardMerchant
	{
		public virtual string MoneyKey { get { return null; } }
		protected DbItemTemplate m_itemTemplate = null;
		protected WorldInventoryItem m_moneyItem = null;
		protected static readonly Dictionary<String, int> m_currencyValues = null;

		/// <summary>
		/// The item to use as currency
		/// </summary>
		public virtual WorldInventoryItem MoneyItem
		{
			get { return m_moneyItem; }
		}

		/// <summary>
		/// The name of the money item.  Defaults to Item Name
		/// </summary>
		public virtual string MoneyItemName
		{
			get
			{
				if (m_moneyItem != null)
					return m_moneyItem.Name;

				return "not found";
			}
		}

		/// <summary>
		/// Assign templates based on MoneyKey
		/// </summary>
		public GameItemCurrencyGuardMerchant() : base() 
		{
			if (MoneyKey != null)
			{
				m_itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(MoneyKey);

				if (m_itemTemplate != null)
					m_moneyItem = WorldInventoryItem.CreateFromTemplate(m_itemTemplate);

				// Don't waste memory on an item template we won't use.
				if (ServerProperties.Properties.BP_EXCHANGE_ALLOW == false)
					m_itemTemplate = null;
			}
		}

		/// <summary>
		/// Populate the currency exchange table
		/// </summary>
		static GameItemCurrencyGuardMerchant()
        {
			if (ServerProperties.Properties.CURRENCY_EXCHANGE_ALLOW == true)
				foreach (string sCurrencyValue in ServerProperties.Properties.CURRENCY_EXCHANGE_VALUES.Split(';'))
				{
					string[] asVal = sCurrencyValue.Split('|');

					if (asVal.Length > 1 && int.TryParse(asVal[1], out int currencyValue) && currencyValue > 0)
					{
						// Don't create a dictionary until there is at least one valid value
						if (m_currencyValues == null)
							m_currencyValues = new Dictionary<string, int>(1);

						m_currencyValues[asVal[0]] = currencyValue;
					}
				} // foreach
		}

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			TurnTo(player, 10000);
			SendInteractMessage(player);
			return true;
		}

		protected virtual void SendInteractMessage(GamePlayer player)
		{
			string text = string.Empty;
			if (m_moneyItem == null || m_moneyItem.Item == null)
			{
				text = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.GetExamineMessages.Nothing");
				ChatUtil.SendDebugMessage(player, "MoneyItem is null!");
			}
			else
			{
				text = MoneyItemName + "s";
			}

			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.GetExamineMessages.BuyItemsFor", this.Name, text), eChatType.CT_Say, eChatLoc.CL_ChatWindow);
		}

		public override void OnPlayerBuy(GamePlayer player, int item_slot, int number)
		{
			if (m_moneyItem == null || m_moneyItem.Item == null)
				return;
			//Get the template
			int pagenumber = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
			int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;

			DbItemTemplate template = this.TradeItems.GetItem(pagenumber, (eMerchantWindowSlot)slotnumber);
			if (template == null) return;

			//Calculate the amout of items
			int amountToBuy = number;
			if (template.PackSize > 0)
				amountToBuy *= template.PackSize;

			if (amountToBuy <= 0) return;

			//Calculate the value of items
			long totalValue = number * template.Price;

			lock (player.Inventory.Lock)
			{
				if (player.Inventory.CountItemTemplate(m_moneyItem.Item.Id_nb, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) < totalValue)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.YouNeed2", totalValue, MoneyItemName), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}
				if (!player.Inventory.AddTemplate(GameInventoryItem.Create(template), amountToBuy, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.NotInventorySpace"), eChatType.CT_System, eChatLoc.CL_SystemWindow);

					return;
				}
				InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, template, amountToBuy);
				//Generate the buy message
				string message;
				if (amountToBuy > 1)
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.BoughtPieces2", amountToBuy, template.GetName(1, false), totalValue, MoneyItemName);
				else
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.Bought2", template.GetName(1, false), totalValue, MoneyItemName);

				var items = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
				int removed = 0;

				foreach (DbInventoryItem item in items)
				{
					if (item.Id_nb != m_moneyItem.Item.Id_nb)
						continue;
					int remFromStack = Math.Min(item.Count, (int)(totalValue - removed));
					player.Inventory.RemoveCountFromStack(item, remFromStack);
					InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template, remFromStack);
					removed += remFromStack;
					if (removed == totalValue)
						break;
				}

				player.Out.SendInventoryItemsUpdate(items);
				player.Out.SendMessage(message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
			}
		}

		/// <summary>
		/// Exchange special currency for merchant currency type
		/// </summary>
		/// <param name="source"></param>
		/// <param name="item"></param>
		/// <returns></returns>
		protected override bool ReceiveGuardItem(GameLiving source, DbInventoryItem item)
		{

			GamePlayer t = source as GamePlayer;
			if (t == null || item == null)
				return false;
			
			if (RewardQuestTemplates.Count > 0)
			{
				foreach (var quest in RewardQuestTemplates)
				{
					quest.Notify(GameLivingEvent.ReceiveItem, this, new ReceiveItemEventArgs(t, this, item));
					return true;
				}
			}

			return false;
		}
	}
	public class GameAtlasGuardMerchant : GameItemCurrencyGuardMerchant
	{
		//Atlas Orbs itemTemplate = token_many
		public override string MoneyKey { get; } = ServerProperties.Properties.ALT_CURRENCY_ID; // remember to set this in server properties

		public override void OnPlayerBuy(GamePlayer player, int item_slot, int number)
		{
			if (m_moneyItem == null || m_moneyItem.Item == null)
				return;
			//Get the template
			int pagenumber = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
			int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;

			DbItemTemplate template = this.TradeItems.GetItem(pagenumber, (eMerchantWindowSlot)slotnumber);
			if (template == null) return;

			//Calculate the amout of items
			int amountToBuy = number;
			if (template.PackSize > 0)
				amountToBuy *= template.PackSize;

			if (amountToBuy <= 0) return;

			//Calculate the value of items
			long totalValue;

			if (ServerProperties.Properties.ORBS_FIRE_SALE)
			{
				totalValue = 0;
			}
			else
			{
				totalValue = number * template.Price;
			}

			var mobRequirement = KillCreditUtils.GetRequiredKillMob(template.Id_nb);

			if (mobRequirement != null && player.Client.Account.PrivLevel == 1)
			{
				var hasCredit = AchievementUtils.CheckPlayerCredit(mobRequirement, player, (int) player.Realm);

				if (!hasCredit)
				{
					player.Out.SendMessage($"You need to defeat {mobRequirement} at least once to purchase {template.Name}", eChatType.CT_Merchant,eChatLoc.CL_SystemWindow);
					return;
				}
			}
			
			lock (player.Inventory.Lock)
			{
				if (player.Inventory.CountItemTemplate(m_moneyItem.Item.Id_nb, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) < totalValue)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.YouNeed2", totalValue, MoneyItemName), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}
				if (!player.Inventory.AddTemplate(GameInventoryItem.Create(template), amountToBuy, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.NotInventorySpace"), eChatType.CT_System, eChatLoc.CL_SystemWindow);

					return;
				}
				InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, template, amountToBuy);
				//Generate the buy message
				string message;
				if (amountToBuy > 1)
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.BoughtPieces2", amountToBuy, template.GetName(1, false), totalValue, MoneyItemName);
				else
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.Bought2", template.GetName(1, false), totalValue, MoneyItemName);

				var items = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
				int removed = 0;

				foreach (DbInventoryItem item in items)
				{
					if (item.Id_nb != m_moneyItem.Item.Id_nb)
						continue;
					int remFromStack = Math.Min(item.Count, (int)(totalValue - removed));
					player.Inventory.RemoveCountFromStack(item, remFromStack);
					InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template, remFromStack);
					removed += remFromStack;
					if (removed == totalValue)
						break;
				}

				player.Out.SendInventoryItemsUpdate(items);
				player.Out.SendMessage(message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
			}
		}
	}
}
