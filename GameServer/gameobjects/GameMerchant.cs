using Blackthorn.GS;
using Discord;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Services;
using DOL.Language;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using static System.Net.WebRequestMethods;

namespace DOL.GS
{
	#region Buyback System
	
	/// <summary>
	/// Represents an item sold by a player that can be bought back
	/// </summary>
	public class BuybackItem
	{
		/// <summary>
		/// The inventory item that was sold
		/// </summary>
		public DbInventoryItem Item { get; set; }
		
		/// <summary>
		/// The price the item was sold for (buyback price)
		/// </summary>
		public long SoldPrice { get; set; }
		
		/// <summary>
		/// Timestamp when the item was sold
		/// </summary>
		public DateTime SoldTime { get; set; }

		/// <summary>
		/// Stable id for this entry, so a buy request names the item rather than a list
		/// position that shifts as soon as anything else is sold or bought back.
		/// </summary>
		public string Id { get; } = Guid.NewGuid().ToString("N");
		
		public BuybackItem(DbInventoryItem item, long soldPrice)
		{
			Item = item;
			SoldPrice = soldPrice;
			SoldTime = DateTime.Now;
		}
	}
	
	#endregion

	/// <summary>
	/// Represents an in-game merchant
	/// </summary>
	public class GameMerchant : GameNPC
	{
		/// <summary>
		/// Property key for storing buyback items in player's TempProperties
		/// </summary>
		public const string BUYBACK_ITEMS_PROPERTY = "merchant_buyback_items";
		
		/// <summary>
		/// Property key for tracking if player is in buyback mode
		/// </summary>
		public const string BUYBACK_MODE_PROPERTY = "merchant_buyback_mode";
		
		
		/// <summary>
		/// Maximum number of items that can be stored for buyback
		/// </summary>
		public const int MAX_BUYBACK_ITEMS = 20;
		#region GetExamineMessages / Interact

		/// <summary>
		/// Random messages merchants say when buying trashloot from players
		/// </summary>
		private static readonly List<string> TrashlootBuyMessages = new List<string>
		{
			"Ah, one person's trash is another's treasure! This will fetch a fair price.",
			"Thank you for bringing this to me. The local craftsmen can make use of such materials.",
			"I always have buyers for items like these. Well done bringing them here.",
			"These oddments and curiosities are exactly what I need for my collection.",
			"You'd be surprised how valuable these trinkets are to the right people.",
			"The locals appreciate merchants who deal in all manner of goods. This helps everyone.",
			"Excellent! I have contacts who specifically seek items of this nature.",
			"These may seem like mere baubles, but they hold value to those who know their worth.",
			"I'm always pleased to purchase such items from reliable suppliers like yourself.",
			"The town benefits when travelers like you bring in diverse goods to trade.",
			"Ah yes, these will sell well to collectors and crafters alike.",
			"You have a good eye for what's worthwhile. These items are quite useful.",
			"The local economy thrives when merchants like myself can offer variety to customers.",
			"I've been hoping someone would bring items like these to my shop.",
			"These curiosities will find eager buyers among the townspeople.",
			"You're doing the community a service by keeping such goods in circulation.",
			"Splendid! Items like these are the lifeblood of any respectable trading post.",
			"I appreciate dealing with someone who understands the value in overlooked items.",
			"The crafters in town will be delighted when I offer these materials for sale.",
			"You've brought exactly the sort of goods that keep my business prosperous."
		};

		/// <summary>
		/// Adds messages to ArrayList which are sent when object is targeted
		/// </summary>
		/// <param name="player">GamePlayer that is examining this object</param>
		/// <returns>list with string messages</returns>
		public override IList GetExamineMessages(GamePlayer player)
		{
			IList list = base.GetExamineMessages(player);
			list.RemoveAt(list.Count - 1);
			list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.GetExamineMessages.YouExamine",
												GetName(0, false, player.Client.Account.Language, this), GetPronoun(0, true, player.Client.Account.Language),
												GetAggroLevelString(player, false)));
			list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.GetExamineMessages.RightClick"));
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
			// Clear buyback mode when player interacts normally
			player.TempProperties.RemoveProperty(BUYBACK_MODE_PROPERTY);

			var buybackList = GetBuybackList(player);
			if (buybackList != null && buybackList.Count > 0)
				SayTo(player, "Do you wish to [buy back] what you sold me?");
			
			TurnTo(player, 10000);
			SendMerchantWindow(player);
			return true;
		}

		/// <summary>
		/// send the merchants item offer window to a player
		/// </summary>
		public virtual void SendMerchantWindow(GamePlayer player)
		{
			player.Out.SendMerchantWindow(m_tradeItems, eMerchantWindowType.Normal);
        }

		public void SendBuyBackMerchantWindow(GamePlayer player)
		{
			eMerchantWindowType windowType = eMerchantWindowType.Normal;
			bool usesLowEndianMerchantWindow = player?.Client?.Version >= GameClient.eClientVersion.Version1125;

			var buybackList = GetBuybackList(player);
			if (buybackList == null || buybackList.Count == 0) return;

            for (byte page = 0; page < MerchantTradeItems.MAX_PAGES_IN_TRADEWINDOWS; page++)
            {

				var buyBackItemsOnPage = buybackList.Skip(page * MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS).Take(MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS).ToList();
				if (buyBackItemsOnPage.Count == 0)
                {
                    continue;
				}

                using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(AbstractPacketLib.GetPacketCode(eServerPackets.MerchantWindow)))
                {
                    pak.WriteByte((byte)buyBackItemsOnPage.Count); //Item count on this page
                    pak.WriteByte((byte)windowType);
                    pak.WriteByte((byte)page); //Page number
					if (!usesLowEndianMerchantWindow)
						pak.WriteByte(0x00); // Unused byte in the pre-1.125 format.

                    for (ushort i = 0; i < MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS && i < buyBackItemsOnPage.Count; i++)
                    {

						var buyback = buyBackItemsOnPage[(int)i];
						if (buyback != null && buyback.Item != null)
						{
							pak.WriteByte((byte)i); //Item index on page
                            pak.WriteByte((byte)buyback.Item.Level);
                            // some objects use this for count
                            int value1;
                            int value2;
                            switch (buyback.Item.Object_Type)
                            {
                                case (int)eObjectType.Arrow:
                                case (int)eObjectType.Bolt:
                                case (int)eObjectType.Poison:
                                case (int)eObjectType.GenericItem:
                                    {
                                        value1 = buyback.Item.PackSize;
                                        value2 = value1 * buyback.Item.Weight;
                                        break;
                                    }
                                case (int)eObjectType.Thrown:
                                    {
                                        value1 = buyback.Item.DPS_AF;
                                        value2 = buyback.Item.PackSize;
                                        break;
                                    }
                                case (int)eObjectType.Shield:
                                    {
                                        value1 = buyback.Item.Type_Damage;
                                        value2 = buyback.Item.Weight;
                                        break;
                                    }
                                case (int)eObjectType.GardenObject:
                                    {
                                        value1 = 0;
                                        value2 = buyback.Item.Weight;
                                        break;
                                    }
                                default:
                                    {
                                        value1 = buyback.Item.DPS_AF;
                                        value2 = buyback.Item.Weight;
                                        break;
                                    }
                            }
                            pak.WriteByte((byte)value1);
                            pak.WriteByte((byte)buyback.Item.SPD_ABS);
                            if (buyback.Item.Object_Type == (int)eObjectType.GardenObject)
                            {
                                pak.WriteByte((byte)(buyback.Item.DPS_AF));
                            }
                            else
                            {
                                pak.WriteByte((byte)(buyback.Item.Hand << 6));
                            }

                            pak.WriteByte((byte)((buyback.Item.Type_Damage << 6) | buyback.Item.Object_Type));
                            //1 if item cannot be used by your class (greyed out)
							bool itemAbilityFlag = false;
							if (player != null && buyback.Item.Template != null)
							{
								BTPlayer btPlayer = player as BTPlayer;
								itemAbilityFlag = btPlayer != null
									? btPlayer.HasAbilityToUseItemMerchant(buyback.Item.Template, page, i)
									: player.HasAbilityToUseItem(buyback.Item.Template);
							}

							// The usability flag changed polarity with the 1.125 merchant
							// packet, along with the integer/string byte order.
							if (usesLowEndianMerchantWindow)
							{
								pak.WriteByte(itemAbilityFlag ? (byte)0x01 : (byte)0x00);
								pak.WriteShortLowEndian((ushort)value2);
								pak.WriteIntLowEndian((uint)buyback.SoldPrice);
								pak.WriteShortLowEndian((ushort)buyback.Item.Model);
							}
							else
							{
								pak.WriteByte(itemAbilityFlag ? (byte)0x00 : (byte)0x01);
								pak.WriteShort((ushort)value2);
								pak.WriteInt((uint)buyback.SoldPrice);
								pak.WriteShort((ushort)buyback.Item.Model);
							}

                            string itemName = buyback.Item.Name; 
							if (buyback.Item.Count > 1)
							{
								itemName = buyback.Item.Count + "x " + itemName;
							}
							if (usesLowEndianMerchantWindow)
								pak.WritePascalStringIntLE(itemName);
							else
								pak.WritePascalString(itemName);
                        }
                        else
                        {
                            if (log.IsErrorEnabled)
                            {

                                log.Error("Merchant item template '" +
											buyback?.Item?.Id_nb +
											"' not found, abort!!!");
                            }

                            return;
                        }
                    }
                    player.Out.SendTCP(pak);
                }
            } 
        } 

		public void SendEmptyBuyBackMerchantWindow(GamePlayer player)
        {
            eMerchantWindowType windowType = eMerchantWindowType.Normal;

            using (var pak = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(AbstractPacketLib.GetPacketCode(eServerPackets.MerchantWindow)))
            {
                pak.WriteByte(0); //Item count on this page
                pak.WriteByte((byte)windowType); //Unknown 0x00
                pak.WriteByte(0); //Page number
                pak.WriteByte(0x00); //Unused
                player.Out.SendTCP(pak);
            }
        }
        public virtual DbItemTemplate GetItem(GamePlayer player, byte pageNumber, eMerchantWindowSlot slot)
        {
            if (IsPlayerInBuybackMode(player))
            {
                int slotNumber = (int)slot;
                int buybackIndex = pageNumber * MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS + slotNumber;
                List<BuybackItem> buybackList = GetBuybackList(player);

                if (pageNumber < MerchantTradeItems.MAX_PAGES_IN_TRADEWINDOWS
                    && slotNumber >= (int)eMerchantWindowSlot.FirstInPage
                    && slotNumber <= (int)eMerchantWindowSlot.LastInPage
                    && buybackList != null
                    && buybackIndex < buybackList.Count)
                {
                    return buybackList[buybackIndex]?.Item?.Template;
                }

                return null;
            }

            return TradeItems.GetItem(pageNumber, (eMerchantWindowSlot)slot);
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
		/// Tracks when an item is purchased in a town for quality assessment eligibility
		/// </summary>
		/// <param name="player">The player who purchased the item</param>
		/// <param name="item">The item that was purchased</param>
		/*
		private void TrackTownPurchase(GamePlayer player, DbInventoryItem item)
		{
			// Check if the merchant is in a town
			var townController = QuestGenTimer.FindTownInfluenceController(
				this.CurrentRegionID, this.X, this.Y, this.Z);
			
			if (townController != null && !string.IsNullOrEmpty(item.Id_nb))
			{
				// Create or update DbItemData record to track town purchase
				var itemData = GameServer.Database.FindObjectByKey<DbItemData>(item.Id_nb);
				if (itemData == null)
				{
					itemData = new DbItemData
					{
						ObjectId = item.ObjectId,
						BoughtInTown = townController.Name,
						CraftedBy = string.Empty,
						EnhancedBy = string.Empty,
						IsCrafted = false
					};
					GameServer.Database.AddObject(itemData);
				}
				else
				{
					itemData.BoughtInTown = townController.Name;
					GameServer.Database.SaveObject(itemData);
				}
			}
		}
		*/
		/// <summary>
		/// What this merchant charges a player for a purchase, before any check that the player can
		/// afford it. The default is the template price times the number of stacks bought; a merchant
		/// that discounts for some players overrides this rather than reworking the buy paths.
		/// </summary>
		protected virtual long GetPurchasePrice(GamePlayer player, DbItemTemplate template, int number)
		{
			return number * template.Price;
		}

		/// <summary>
		/// Called when a player buys an item
		/// </summary>
		/// <param name="player">The player making the purchase</param>
		/// <param name="item_slot">slot of the item to be bought</param>
		/// <param name="number">Number to be bought</param>
		/// <returns>true if buying is allowed, false if buying should be prevented</returns>
		public virtual void OnPlayerBuy(GamePlayer player, int item_slot, int number)
		{
			if (TryHandleBuybackPurchase(player, item_slot, number))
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
			long totalValue = GetPurchasePrice(player, template, number);

			lock (player.Inventory.Lock)
			{
				if (player.GetCurrentMoney() < totalValue)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.YouNeed", Money.GetString(totalValue)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}

				if (!this.IsWithinRadius(player, GS.ServerProperties.Properties.WORLD_PICKUP_DISTANCE)) // tested
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerSell.TooFarAway", GetName(0, true)), eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
					return;
				}
				var item = GameInventoryItem.Create(template);

                if (!player.Inventory.AddTemplate(item, amountToBuy, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.NotInventorySpace"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}
				
				// TrackTownPurchase(player, item);
				
				InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, template, amountToBuy);
				//Generate the buy message
				string message;
				if (amountToBuy > 1)
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.BoughtPieces", amountToBuy, template.GetName(1, false), Money.GetString(totalValue));
				else
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.Bought", template.GetName(1, false), Money.GetString(totalValue));

				// Check if player has enough money and subtract the money
				long moneyBeforePurchase = player.GetCurrentMoney();
				if (!player.RemoveMoney(EMoneySink.MerchantPurchase, new global::DOL.GS.Services.MoneyContext("Item", template.Id_nb, template.Name, amountToBuy), totalValue, message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow))
				{
					throw new Exception("Money amount changed while adding items.");
				}
				EconomyGuardService.RecordMerchantPurchase(player, template, totalValue, moneyBeforePurchase, player.GetCurrentMoney());

                InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, totalValue);

                BTPlayer btPlayer = player as BTPlayer;
                btPlayer.OnDoAction(EPlayerAction.BuyItemFromMerchant, new BuyItemFromMerchantEventArgs(item, amountToBuy));
            }
		}

		public virtual bool OnPlayerBuy(GamePlayer player, int item_slot, int pagenumber, int number, bool ignoreRangeRequirement = false)
		{
			//Get the template
			int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;

			DbItemTemplate template = this.TradeItems.GetItem(pagenumber, (eMerchantWindowSlot)slotnumber);
			if (template == null) return false;

			//Calculate the amout of items
			int amountToBuy = number;
			if (template.PackSize > 0)
				amountToBuy *= template.PackSize;

			if (amountToBuy <= 0) return false;

            //Calculate the value of items
            long totalValue = GetPurchasePrice(player, template, number);

			return TryCompletePurchase(player: player, template: template, amountToBuy: amountToBuy, totalValue: totalValue, ignoreRangeRequirement: ignoreRangeRequirement);
		}

		/// <summary>
		/// Buys an exact number of items rather than whole packs, charging the per-item price.
		/// </summary>
		public virtual bool OnPlayerBuyUnits(GamePlayer player, int item_slot, int pagenumber, int count, bool ignoreRangeRequirement = false)
		{
			if (count <= 0) return false;

			int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
			DbItemTemplate template = this.TradeItems.GetItem(pagenumber, (eMerchantWindowSlot)slotnumber);
			if (template == null) return false;

			return TryCompletePurchase(player: player, template: template, amountToBuy: count, totalValue: count * template.UnitPrice, ignoreRangeRequirement: ignoreRangeRequirement);
		}

		private bool TryCompletePurchase(GamePlayer player, DbItemTemplate template, int amountToBuy, long totalValue, bool ignoreRangeRequirement)
		{
			lock (player.Inventory.Lock)
			{

				if (player.GetCurrentMoney() < totalValue)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.YouNeed", Money.GetString(totalValue)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
				}

				if (!ignoreRangeRequirement && !this.IsWithinRadius(player, GS.ServerProperties.Properties.WORLD_PICKUP_DISTANCE)) // tested
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerSell.TooFarAway", GetName(0, true)), eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
                    return false;
				}

                var item = GameInventoryItem.Create(template);
                if (!player.Inventory.AddTemplate(item, amountToBuy, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.NotInventorySpace"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
				}
				
				// TrackTownPurchase(player, item);
				
				InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, template, amountToBuy);
				//Generate the buy message
				string message;
				if (amountToBuy > 1)
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.BoughtPieces", amountToBuy, template.GetName(1, false), Money.GetString(totalValue));
				else
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.Bought", template.GetName(1, false), Money.GetString(totalValue));

				// Check if player has enough money and subtract the money
				long moneyBeforePurchase = player.GetCurrentMoney();
				if (!player.RemoveMoney(EMoneySink.MerchantPurchase, new global::DOL.GS.Services.MoneyContext("Item", template.Id_nb, template.Name, amountToBuy), totalValue, message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow))
				{
					throw new Exception("Money amount changed while adding items.");
				}
				EconomyGuardService.RecordMerchantPurchase(player, template, totalValue, moneyBeforePurchase, player.GetCurrentMoney());


                BTPlayer btPlayer = player as BTPlayer;
                btPlayer.OnDoAction(EPlayerAction.BuyItemFromMerchant, new BuyItemFromMerchantEventArgs(item, amountToBuy));

                InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, totalValue);
			}
			return true;
		}


		/// <summary>
		/// Called when a player buys an item
		/// </summary>
		/// <param name="player">The player making the purchase</param>
		/// <param name="item_slot">slot of the item to be bought</param>
		/// <param name="number">Number to be bought</param>
		/// <param name="TradeItems"></param>
		/// <returns>true if buying is allowed, false if buying should be prevented</returns>
		public static void OnPlayerBuy(GamePlayer player, int item_slot, int number, MerchantTradeItems TradeItems, bool auditHousingPurchase = false)
		{
			//Get the template
			int pagenumber = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
			int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;

			DbItemTemplate template = TradeItems.GetItem(pagenumber, (eMerchantWindowSlot)slotnumber);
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
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.YouNeed", Money.GetString(totalValue)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}
				var item = GameInventoryItem.Create(template);

                var townController = QuestGenTimer.FindTownInfluenceController(
                    player.CurrentRegionID, player.X, player.Y, player.Z);
                if (!TownPurchaseTracking.AddToBackpack(player.Inventory, item, amountToBuy, townController?.Name))
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.NotInventorySpace"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}

				InventoryLogging.LogInventoryAction("(TRADEITEMS;" + TradeItems.ItemsListID + ")", player, eInventoryActionType.Merchant, template, amountToBuy);
				//Generate the buy message
				string message;
				if (amountToBuy > 1)
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.BoughtPieces", amountToBuy, template.GetName(1, false), Money.GetString(totalValue));
				else
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.Bought", template.GetName(1, false), Money.GetString(totalValue));

				// Check if player has enough money and subtract the money
				long moneyBeforePurchase = player.GetCurrentMoney();
				if (!player.RemoveMoney(EMoneySink.MerchantPurchase, new global::DOL.GS.Services.MoneyContext("Item", template.Id_nb, template.Name, amountToBuy), totalValue, message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow))
				{
					throw new Exception("Money amount changed while adding items.");
				}
				EconomyGuardService.RecordMerchantPurchase(player, template, totalValue, moneyBeforePurchase, player.GetCurrentMoney());

				if (auditHousingPurchase)
				{
					AuditLogService.Record(player, AuditLogService.HousingItemBought, new
					{
						player = AuditLogService.SnapshotPlayer(player),
						item = AuditLogService.SnapshotItem(item),
						count = amountToBuy,
						unitPrice = template.Price,
						totalPrice = totalValue,
						merchant = TradeItems.ItemsListID
					});
				}

				BTPlayer btPlayer = player as BTPlayer;
                btPlayer.OnDoAction(EPlayerAction.BuyItemFromMerchant, new BuyItemFromMerchantEventArgs(item, amountToBuy));
                InventoryLogging.LogInventoryAction(player, "(TRADEITEMS;" + TradeItems.ItemsListID + ")", eInventoryActionType.Merchant, totalValue);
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
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerSell.CantBeSold"), eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!this.IsWithinRadius(player, GS.ServerProperties.Properties.WORLD_PICKUP_DISTANCE)) // tested
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerSell.TooFarAway", GetName(0, true)), eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
				return;
			}

			long itemValue = 0;

			// Determine item value for housing indoor items (Incantation Merchant, Houses, etc.)
			if (item.PackageID == "PlayerHousing")
			{
                itemValue = item.Template.Price;
            }
			else
			{
                itemValue = OnPlayerAppraise(player, item, true);
            }

			if (itemValue == 0)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerSell.IsntInterested", GetName(0, true), item.GetName(0, false)), eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
				return;
			}

			if (player.Inventory.RemoveItem(item))
			{
				// Add item to buyback list before giving money
				AddItemToBuybackList(player, item, itemValue);
				
				string message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerSell.GivesYou", GetName(0, true), Money.GetString(itemValue), item.GetName(0, false));
				player.AddMoney(EMoneySource.SellItem, new DOL.GS.Services.EconomyRewardSource(item.Id_nb, item.Name),
					itemValue, message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
				InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template, item.Count);
				InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, itemValue);
				
				// Mark item as deleted in database
				QualityAssessmentService.MarkItemAsDeleted(item);
				
				// Check if the item is trashloot and the merchant is in a town
				if (false && item.PackageID == "trashloot" && player is BTPlayer btPlayer)
				{
					// Find the town influence controller for this merchant's location
					var townController = QuestGenTimer.FindTownInfluenceController(
						(ushort)this.CurrentRegionID, this.X, this.Y, this.Z);
						
					if (townController != null)
					{
						// Calculate influence gain based on item level/tier
						int influenceGain  = item.Count;
						
						// Award town influence
						btPlayer.IncreaseEntityInfluence(townController.Name, influenceGain);

                        btPlayer.WebSocket.SendPlayerInfo();
                        // Say a random trashloot purchase message
                        if (TrashlootBuyMessages.Count > 0)
						{
							int randomIndex = Util.Random(0, TrashlootBuyMessages.Count - 1);
							string randomMessage = TrashlootBuyMessages[randomIndex];
							SayTo(player, randomMessage);
						}
					}
					else
					{
						// If not in a town, just give a generic message
						if (TrashlootBuyMessages.Count > 0)
						{
							int randomIndex = Util.Random(0, TrashlootBuyMessages.Count - 1);
							string randomMessage = TrashlootBuyMessages[randomIndex];
							SayTo(player, randomMessage);
						}
					}
				}

                // Selling used to swap the native merchant window over to the buyback list after
                // every sale. Only refresh a buyback view the player already has open.
                if (IsPlayerInBuybackMode(player))
                    ShowBuybackWindow(player, false);
                BTUIBuybackWindow.RefreshIfOpen(player);
                return;
			}
			else
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerSell.CantBeSold"), eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
			 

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

			long val = NativeItemTooltipPrice.CalculateAppraisal(item, ServerProperties.Properties.ITEM_SELL_RATIO);

			if (!silent)
			{
				string message;
				if (val == 0)
				{
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerSell.IsntInterested", GetName(0, true), item.GetName(0, false));
				}
				else
				{
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerAppraise.Offers", GetName(0, true), Money.GetString(val), item.GetName(0, false));
				}
				player.Out.SendMessage(message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
			}
			return val;
		}

		#endregion
		
		#region Buyback System
		
		/// <summary>
		/// Adds an item to the player's buyback list
		/// </summary>
		/// <param name="player">The player who sold the item</param>
		/// <param name="item">The item that was sold</param>
		/// <param name="soldPrice">The price it was sold for</param>
		protected virtual void AddItemToBuybackList(GamePlayer player, DbInventoryItem item, long soldPrice)
		{
			if (player == null || item == null || soldPrice <= 0)
				return;
				
			// Get or create the buyback list
			var buybackList = player.TempProperties.GetProperty<List<BuybackItem>>(BUYBACK_ITEMS_PROPERTY);
			if (buybackList == null)
			{
				buybackList = new List<BuybackItem>();
				player.TempProperties.SetProperty(BUYBACK_ITEMS_PROPERTY, buybackList);
			}
			
			var buybackItem = new BuybackItem(SnapshotForBuyback(item), soldPrice);
			
			// Add to the beginning of the list (most recent first)
			buybackList.Insert(0, buybackItem);
			
			// Limit the list size
			while (buybackList.Count > MAX_BUYBACK_ITEMS)
			{
				buybackList.RemoveAt(buybackList.Count - 1);
			}
		}
		
		/// <summary>
		/// Copies an item as a new, unpersisted inventory row, so buyback never reuses a row
		/// that has been sold (deleted) or removed again.
		/// </summary>
		private static DbInventoryItem SnapshotForBuyback(DbInventoryItem item)
		{
			var itemSnapshot = GameInventoryItem.Create(item);
			itemSnapshot.ObjectId = DOL.Database.UniqueID.IdGenerator.GenerateID();
			itemSnapshot.IsPersisted = false;
			itemSnapshot.AllowAdd = true;
			itemSnapshot.OwnerID = null;
			// ItemData contains enhancement/progression state that is not present in
			// the item template. Copy it to the new inventory row so buyback restores
			// the item faithfully without reusing the deleted row's relation.
			BlackthornPatternItemCopyHelper.CopyProgressionData(item, itemSnapshot);
			return itemSnapshot;
		}

		/// <summary>
		/// Gets the buyback list for a player
		/// </summary>
		public static List<BuybackItem> GetBuybackList(GamePlayer player)
		{
			return player?.TempProperties.GetProperty<List<BuybackItem>>(BUYBACK_ITEMS_PROPERTY);
		}

		private static GameMerchant GetActiveBuybackMerchant(GamePlayer player)
		{
			if (player == null)
				return null;

			object buybackMerchant = player.TempProperties.GetProperty<object>(BUYBACK_MODE_PROPERTY);
			if (buybackMerchant is GameMerchant merchant)
				return merchant;

			if (buybackMerchant is string merchantId && !string.IsNullOrEmpty(merchantId))
				return NpcMgr.GetNPCByInternalID(merchantId) as GameMerchant;

			return null;
		}

		protected bool IsPlayerInBuybackMode(GamePlayer player)
		{
			if (player == null)
				return false;

			// Keep the actual merchant in the temporary state. Script-created merchants
			// may not have an InternalID, and storing null removes the property entirely.
			object buybackMerchant = player.TempProperties.GetProperty<object>(BUYBACK_MODE_PROPERTY);
			if (ReferenceEquals(buybackMerchant, this))
				return true;

			// Accept the old ID-based marker while players transition from the previous
			// implementation, but never rely on it for new buyback sessions.
			return buybackMerchant is string merchantId
				&& !string.IsNullOrEmpty(InternalID)
				&& string.Equals(merchantId, InternalID, StringComparison.Ordinal);
		}

		/// <summary>
		/// Handles a buy request when the player is looking at this merchant's
		/// buyback window. This is public so the packet entry point can apply the
		/// buyback gate before dispatching to any merchant-specific OnPlayerBuy
		/// override.
		/// </summary>
		public bool TryHandleBuybackPurchase(GamePlayer player, int item_slot, int number)
		{
			if (!IsPlayerInBuybackMode(player))
				return false;

			OnPlayerBuyback(player, item_slot, number);
			return true;
		}

		/// <summary>
		/// Handles a buy request against the merchant that opened the player's
		/// buyback window, even if the client target changed before the request
		/// arrived.
		/// </summary>
		public static bool TryHandleActiveBuybackPurchase(GamePlayer player, int item_slot, int number)
		{
			GameMerchant merchant = GetActiveBuybackMerchant(player);
			if (merchant == null)
				return false;

			merchant.OnPlayerBuyback(player, item_slot, number);
			return true;
		}
		
		/// <summary>
		/// Shows the buyback window to a player
		/// </summary>
		protected virtual void ShowBuybackWindow(GamePlayer player, bool sendEmptyListOnZero = true)
		{
			if (player == null)
				return;

			var buybackList = GetBuybackList(player);
			
			if (buybackList == null || buybackList.Count == 0)
			{
				player.TempProperties.RemoveProperty(BUYBACK_MODE_PROPERTY);
				SayTo(player, "You haven't sold me anything that I can sell back to you.");
				if (sendEmptyListOnZero)
				{
					SendEmptyBuyBackMerchantWindow(player);
				}
				return;
			}
			
			// Set buyback mode
			player.TempProperties.SetProperty(BUYBACK_MODE_PROPERTY, this);

			SendBuyBackMerchantWindow(player);

            SayTo(player, "Here are the items you've sold me. You may buy them back for the same price.");
		}
		
		/// <summary>
		/// Handles a player buying back an item from the native merchant window
		/// </summary>
		protected virtual void OnPlayerBuyback(GamePlayer player, int item_slot, int number)
		{
			if (player == null || number <= 0)
				return;

			var buybackList = GetBuybackList(player);
			if (buybackList == null || buybackList.Count == 0 || item_slot < 0 || item_slot >= buybackList.Count)
			{
				player.Out.SendMessage("This item is no longer available for buyback.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
				ShowBuybackWindow(player, true);
				return;
			}

			if (TryBuyback(player, buybackList[item_slot]?.Id, out string error))
				ShowBuybackWindow(player);
			else if (!string.IsNullOrEmpty(error))
				player.Out.SendMessage(error, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
		}

		/// <summary>
		/// Buys back one entry of the player's buyback list, named by its <see cref="BuybackItem.Id"/>.
		/// Must run on the game loop. Returns false with a player-facing error when nothing was bought.
		/// </summary>
		public bool TryBuyback(GamePlayer player, string buybackId, out string error)
		{
			error = null;
			if (player == null)
				return false;

			var buybackList = GetBuybackList(player);
			int buybackIndex = buybackList == null || string.IsNullOrEmpty(buybackId)
				? -1
				: buybackList.FindIndex(entry => entry?.Id == buybackId);
			BuybackItem buybackItem = buybackIndex < 0 ? null : buybackList[buybackIndex];
			if (buybackItem == null || buybackItem.Item == null || buybackItem.SoldPrice <= 0)
			{
				error = "This item is no longer available for buyback.";
				return false;
			}

			long totalValue = buybackItem.SoldPrice;

			lock (player.Inventory.Lock)
			{
				if (!IsWithinRadius(player, GS.ServerProperties.Properties.WORLD_PICKUP_DISTANCE))
				{
					error = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerSell.TooFarAway", GetName(0, true));
					return false;
				}

				if (player.GetCurrentMoney() < totalValue)
				{
					error = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.YouNeed", Money.GetString(totalValue));
					return false;
				}

				if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, buybackItem.Item))
				{
					error = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.NotInventorySpace");
					return false;
				}

				// Take the entry off the list before charging, so it can never be bought twice,
				// and never hand the item over unpaid: if the charge fails, take it back.
				buybackList.Remove(buybackItem);

				string message = $"You buy back {buybackItem.Item.GetName(0, false)} for {Money.GetString(totalValue)}.";
				if (!player.RemoveMoney(EMoneySink.MerchantPurchase, buybackItem.Item, totalValue, message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow))
				{
					DbInventoryItem given = buybackItem.Item;
					player.Inventory.RemoveItem(given);
					buybackItem.Item = SnapshotForBuyback(given);
					buybackList.Insert(Math.Min(buybackIndex, buybackList.Count), buybackItem);
					error = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.YouNeed", Money.GetString(totalValue));
					return false;
				}

				// Deliberately not EconomyGuardService.RecordMerchantPurchase: that counts crafting
				// material purchases as expenses that offset later sale income, so selling and
				// buying back materials would build credit that hides real gold income.
				InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, buybackItem.Item.Template, buybackItem.Item.Count);
				InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, totalValue);

				if (AuditLogService.IsHighUtility(buybackItem.Item))
				{
					AuditLogService.Record(player, AuditLogService.HighUtilityItemBoughtBack, new
					{
						player = AuditLogService.SnapshotPlayer(player),
						merchant = new { id = InternalID, Name },
						item = AuditLogService.SnapshotItem(buybackItem.Item),
						moneyPaid = totalValue
					});
				}
			}

			return true;
		}

            /// <summary>
            /// Called when this NPC receives a whisper from a living
            /// </summary>
        public override bool WhisperReceive(GameLiving source, string str)
		{
			if (!base.WhisperReceive(source, str))
				return false;
				
			GamePlayer player = source as GamePlayer;
			if (player == null)
				return true;
				
			// Check for "buy back" or "buyback" whisper (case-insensitive)
			string lowerStr = str.ToLower().Trim();
			if (lowerStr == "buy back" || lowerStr == "buyback")
			{
				// Clear any previous buyback mode
				player.TempProperties.RemoveProperty(BUYBACK_MODE_PROPERTY);

				// Launcher players get the BTUI Buyback window; the native merchant window
				// fallback is kept for anyone playing without the launcher.
				if (BTUIBuybackWindow.TryOpen(this, player))
					return true;

				ShowBuybackWindow(player);
				return true;
			}
			
			return true;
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
			DbMob merchant = (DbMob)merchantobject;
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
			merchant.Realm = (byte)Realm;
			merchant.RoamingRange = RoamingRange;
			merchant.Model = Model;
			merchant.Size = Size;
			merchant.Level = Level;
			merchant.Gender = (byte)Gender;
			merchant.Flags = (uint)Flags;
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

	public class GameBountyMerchant : GameMerchant
	{
		protected readonly static Dictionary<string, int> m_currencyValues = null;

		/// <summary>
		/// Populate bp conversion rates
		/// </summary>
		static GameBountyMerchant()
		{
			if (ServerProperties.Properties.BP_EXCHANGE_ALLOW && m_currencyValues == null)
				foreach (string sCurrencyValue in ServerProperties.Properties.BP_EXCHANGE_VALUES.Split(';'))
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

		public override void SendMerchantWindow(GamePlayer player)
		{
			player.Out.SendMerchantWindow(m_tradeItems, eMerchantWindowType.Bp);
		}

		/// <summary>
		/// Exchange special currency for BPs
		/// </summary>
		/// <param name="source"></param>
		/// <param name="item"></param>
		/// <returns></returns>
		public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
		{
			if (source is GamePlayer player && item != null && m_currencyValues != null
				&& m_currencyValues.TryGetValue(item.Id_nb, out int value) && value > 0)
			{
				player.GainBountyPoints(item.Count * value);
				player.Inventory.RemoveItem(item);
				return true;
			}
			if (RewardQuestTemplates.Count > 0)
			{
				foreach (var quest in RewardQuestTemplates)
				{
					quest.Notify(GameLivingEvent.ReceiveItem, this, new ReceiveItemEventArgs(source, this, item));
				}
			}

			return base.ReceiveItem(source, item);
		}

		public override void OnPlayerBuy(GamePlayer player, int item_slot, int number)
		{
			if (TryHandleBuybackPurchase(player, item_slot, number))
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
				if (player.BountyPoints < totalValue)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.YouNeedBP", totalValue), eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
				if (number > 1)
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.BoughtPiecesBP", number, template.GetName(1, false), totalValue);
				else
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.BoughtBP", template.GetName(1, false), totalValue);
				player.BountyPoints -= totalValue;
				player.Out.SendUpdatePoints();
				player.Out.SendMessage(message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
			}

		}
	}

	public class GameChampionMerchant : GameMerchant
	{
		public override void OnPlayerBuy(GamePlayer player, int item_slot, int number)
		{
			if (TryHandleBuybackPurchase(player, item_slot, number))
				return;

			/*
			int page = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
			if (player.ChampionLevel >= page + 2)
				return base.OnPlayerBuy(player, item_slot, number);
			else
			{
				player.Out.SendMessage("You must be Champion Level " + (page + 2) + " or higher to be able to buy this horse!", eChatType.CT_Say, eChatLoc.CL_PopupWindow);
				return false;
			}
			 */
		}

	}

	/// <summary>
	/// A merchant that uses an item as currency instead of money
	/// </summary>
	public abstract class GameItemCurrencyMerchant : GameMerchant
	{
		public virtual string MoneyKey { get { return null; } }
		public virtual string[] GetMoneyKeys() { return null; }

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
                if (GetMoneyKeys() != null)
                {
                    List<string> names = new List<string>();
                    foreach (string key in GetMoneyKeys())
                    {
                        var template = GameServer.Database.FindObjectByKey<DbItemTemplate>(key);
                        if (template != null)
                            names.Add(template.Name);
                    }
                    if (names.Count == 1)
                        return names[0];

                    // if you have more than one currency, combine them into a single string
                    return $"{string.Join(", ", names.Take(names.Count - 1))} or {names.Last()}";
                }
                else if (m_moneyItem != null)
                {
                    return m_moneyItem.Name;
                }

                return "unknown currency";
            }
        }

        protected virtual string GetFormattedCurrencyNames(string[] keys, bool combine = false)
        {
            var names = new List<string>();

            foreach (var key in keys)
            {
                var tpl = GameServer.Database.FindObjectByKey<DbItemTemplate>(key);
                if (tpl != null)
                    names.Add(tpl.Name + "s");
            }

            if (names.Count == 0)
                return "unknown currency";

            if (combine)
            {
                if (names.Count == 1)
                    return names[0];
                if (names.Count == 2)
                    return $"combined {names[0]} and {names[1]}";
                return $"combined {string.Join(", ", names.Take(names.Count - 1))} and {names.Last()}";
            }
            else
            {
                if (names.Count == 1)
                    return names[0];
                if (names.Count == 2)
                    return $"{names[0]} or {names[1]}";
                return $"{string.Join(", ", names.Take(names.Count - 1))}, or {names.Last()}";
            }
        }


        /// <summary>
        /// Assign templates based on MoneyKey(s)
        /// </summary>
        public GameItemCurrencyMerchant() : base()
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
			else if (GetMoneyKeys() != null)
			{
				foreach (string key in GetMoneyKeys())
				{
					m_itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(key);
					if (m_itemTemplate != null)
					{
						m_moneyItem = WorldInventoryItem.CreateFromTemplate(m_itemTemplate);
						break;
					}
                }

                // Don't waste memory on an item template we won't use.
                if (ServerProperties.Properties.BP_EXCHANGE_ALLOW == false)
                    m_itemTemplate = null;
            }
		}

		/// <summary>
		/// Populate the currency exchange table
		/// </summary>
		static GameItemCurrencyMerchant()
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

		public override void SendMerchantWindow(GamePlayer player)
		{
			player.Out.SendMerchantWindow(m_tradeItems, eMerchantWindowType.Count);
		}

        protected virtual void SendInteractMessage(GamePlayer player)
        {
            string text;

            if (GetMoneyKeys() != null && GetMoneyKeys().Length > 0)
            {
                text = GetFormattedCurrencyNames(GetMoneyKeys(), combine: false);
            }
            else if (m_moneyItem == null || m_moneyItem.Item == null)
            {
                text = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.GetExamineMessages.Nothing");
                ChatUtil.SendDebugMessage(player, "MoneyItem is null!");
            }
            else
            {
                text = m_moneyItem.Name + "s";
            }

            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.GetExamineMessages.BuyItemsFor", this.Name, text), eChatType.CT_Say, eChatLoc.CL_ChatWindow);
        }


        public override void OnPlayerBuy(GamePlayer player, int item_slot, int number)
        {
            if (TryHandleBuybackPurchase(player, item_slot, number))
                return;

            int pagenumber = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
            int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;

            DbItemTemplate template = this.TradeItems.GetItem(pagenumber, (eMerchantWindowSlot)slotnumber);
            if (template == null) return;

            int amountToBuy = number;
            if (template.PackSize > 0)
                amountToBuy *= template.PackSize;

            if (amountToBuy <= 0) return;

            long totalCost = number * template.Price;

            if (totalCost == 0)
            {
                lock (player.Inventory.Lock)
                {
                    var item = GameInventoryItem.Create(template);
                    if (!player.Inventory.AddTemplate(item, amountToBuy, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                    {
                        player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language,
                            "GameMerchant.OnPlayerBuy.NotInventorySpace"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    var items = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    player.Out.SendInventoryItemsUpdate(items);

                    string message = LanguageMgr.TryTranslateOrDefault(
                        player,
                        "You just bought {0}.",
                        "GameMerchant.OnPlayerBuy.BoughtFree",
                        template.GetName(1, false));
                    player.Out.SendMessage(message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);

                    if (player is BTPlayer btPlayer)
                        btPlayer.OnDoAction(EPlayerAction.BuyItemFromMerchant, new BuyItemFromMerchantEventArgs(item, amountToBuy));
                }

                return;
            }

            string[] currencyKeys = GetMoneyKeys();

            lock (player.Inventory.Lock)
            {
                int totalAvailable = 0;
                foreach (string key in currencyKeys)
                {
                    totalAvailable += player.Inventory.CountItemTemplate(key, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                }

                if (totalAvailable < totalCost)
                {
                    player.Out.SendMessage(LanguageMgr.GetTranslation(
                        player.Client.Account.Language,
                        "GameMerchant.OnPlayerBuy.YouNeed2",
                        totalCost,
                        MoneyItemName), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                var boughtItem = GameInventoryItem.Create(template);
                if (!player.Inventory.AddTemplate(boughtItem, amountToBuy, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language,
                        "GameMerchant.OnPlayerBuy.NotInventorySpace"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                int removed = 0;
                HashSet<string> usedCurrencyIds = new();
                var items = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                foreach (string key in currencyKeys)
                {
                    foreach (DbInventoryItem item in items)
                    {
                        if (item.Id_nb != key)
                            continue;

                        int remFromStack = Math.Min(item.Count, (int)(totalCost - removed));
                        player.Inventory.RemoveCountFromStack(item, remFromStack);
                        InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template, remFromStack);

                        removed += remFromStack;
                        usedCurrencyIds.Add(key); // Save, which Currency is used

                        if (removed >= totalCost)
                            break;
                    }
                    if (removed >= totalCost)
                        break;
                }

                bool usedMultipleCurrencies = usedCurrencyIds.Count > 1;
                string formattedCurrencyName = GetFormattedCurrencyNames(usedCurrencyIds.ToArray(), usedMultipleCurrencies);

                player.Out.SendInventoryItemsUpdate(items);
                string message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.Bought3", template.GetName(1, false), totalCost, formattedCurrencyName);
                player.Out.SendMessage(message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);

                if (player is BTPlayer btPlayer)
                    btPlayer.OnDoAction(EPlayerAction.BuyItemFromMerchant, new BuyItemFromMerchantEventArgs(boughtItem, amountToBuy));
            }
        }

        /// <summary>
        /// Exchange special currency for merchant currency type
        /// </summary>
        /// <param name="source"></param>
        /// <param name="item"></param>
        /// <returns></returns>
        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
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

			// if (source is GamePlayer player && item != null && m_currencyValues != null
			// 	&& m_currencyValues.TryGetValue(item.Id_nb, out int receiveCost)
			// 	&& m_currencyValues.TryGetValue(MoneyKey, out int giveCost))
			// {
			// 	int giveCount = item.Count * receiveCost / giveCost;
			//
			// 	if (giveCount > 0)
			// 	{
			// 		// Create and give new item to player
			// 		InventoryItem newItem = GameInventoryItem.Create(m_itemTemplate);
			// 		newItem.OwnerID = player.InternalID;
			// 		newItem.Count = giveCount;
			//
			// 		if (!player.Inventory.AddTemplate(newItem, newItem.Count, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
			// 			player.CreateItemOnTheGround(newItem);
			//
			// 		// Remove received items
			// 		InventoryItem playerItem = player.Inventory.GetItem((eInventorySlot)item.SlotPosition);
			// 		playerItem.Count -= giveCount * giveCost;
			//
			// 		if (playerItem.Count < 1)
			// 			player.Inventory.RemoveItem(item);
			//
			// 		return true;
			// 	}
			// }
			//
			// return base.ReceiveItem(source, item);
		}
	}

    public class GameHousingTokenMerchant : GameMerchant
    {
        public static Dictionary<string, GameLocation> _tokenDestinations =
            new()
            {
                // Item Id_nb, new Tuple<>(Region, X, Y, Z, Heading)
                // ALBION
                {"caerwent_entrance", new GameLocation("", 2, 584832, 561279, 3576, 2144)},
                {"caerwent_market", new GameLocation("", 2, 557035, 560048, 3624, 1641)},
                {"rilan_market", new GameLocation("", 2, 559906, 491141, 3392, 1829)},
                {"brisworthy_market", new GameLocation("", 2, 489474, 489323, 3600, 3633)},
                {"stoneleigh_market", new GameLocation("", 2, 428964, 490962, 3624, 1806)},
                {"chiltern_market", new GameLocation("", 2, 428128, 557606, 3624, 3888)},
                {"sherborne_market", new GameLocation("", 2, 428840, 622221, 3248, 1813)},
                {"aylesbury_market", new GameLocation("", 2, 492794, 621373, 3624, 1643)},
                {"old_sarum_market", new GameLocation("", 2, 560030, 622022, 3624, 1819)},
                {"dalton_market", new GameLocation("", 2, 489334, 559242, 3720, 1821)},

                // MIDGARD
                {"erikstaad_entrance", new GameLocation("", 102, 526881, 561661, 3633, 80)},
                {"erikstaad_market", new GameLocation("", 102, 554099, 565239, 3624, 504)},
                {"arothi_market", new GameLocation("", 102, 558093, 485250, 3488, 1231)},
                {"kaupang_market", new GameLocation("", 102, 625574, 483303, 3592, 2547)},
                {"stavgaard_market", new GameLocation("", 102, 686901, 490396, 3744, 332)},
                {"carlingford_market", new GameLocation("", 102, 625056, 557887, 3696, 1366)},
                {"holmestrand_market", new GameLocation("", 102, 686903, 556050, 3712, 313)},
                {"nittedal_market", new GameLocation("", 102, 689199, 616329, 3488, 1252)},
                {"frisia_market", new GameLocation("", 102, 622620, 615491, 3704, 804)},
                {"wyndham_market", new GameLocation("", 102, 555839, 621432, 3744, 314)},

                // HIBERNIA
                {"meath_entrance", new GameLocation("", 202, 555246, 526470, 3008, 1055)},
                {"meath_market", new GameLocation("", 202, 564448, 559995, 3008, 1024)},
                {"kilcullen_market", new GameLocation("", 202, 618653, 561227, 3032, 3087)},
                {"aberillan_market", new GameLocation("", 202, 615145, 619457, 3008, 3064)},
                {"torrylin_market", new GameLocation("", 202, 566890, 620027, 3008, 1500)},
                {"tullamore_market", new GameLocation("", 202, 560999, 692301, 3032, 1030)},
                {"broughshane_market", new GameLocation("", 202, 618653, 692296, 3032, 3090)},
                {"moycullen_market", new GameLocation("", 202, 495552, 686733, 2960, 1077)},
                {"saeranthal_market", new GameLocation("", 202, 493148, 620361, 2952, 2471)},
                {"dunshire_market", new GameLocation("", 202, 495494, 555646, 2960, 1057)}
            };

        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            if (source is not GamePlayer player)
                return false;

            if (!player.IsWithinRadius(this, 500))
            {
                player.Out.SendMessage($"You are to far away to give anything to {Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (item == null) return base.ReceiveItem(source, item);
            if (!_tokenDestinations.TryGetValue(item.Id_nb, out GameLocation destination))
                return base.ReceiveItem(source, item);
            player.MoveTo(destination);
            player.Inventory.RemoveItem(item);
            InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template, item.Count);
            //player.SaveIntoDatabase();
            return true;

        }
		
    }
    
	public class GameBloodSealsMerchant : GameItemCurrencyMerchant
	{
		public override string MoneyKey { get { return "BloodSeal"; } }
	}

	// Which item ids spend as which seal tier is defined once, in DarknessFallsSeals.

	public class GameDiamondSealsMerchant : GameItemCurrencyMerchant
	{
        public override string[] GetMoneyKeys() { return DarknessFallsSeals.GetMoneyKeys(DarknessFallsSeals.Diamond); }
    }

	public class GameSapphireSealsMerchant : GameItemCurrencyMerchant
	{
        public override string[] GetMoneyKeys() { return DarknessFallsSeals.GetMoneyKeys(DarknessFallsSeals.Sapphire); }
    }

    public class GameEmeraldSealsMerchant : GameItemCurrencyMerchant
	{
        public override string[] GetMoneyKeys() { return DarknessFallsSeals.GetMoneyKeys(DarknessFallsSeals.Emerald); }
    }

	public class GameAuruliteMerchant : GameItemCurrencyMerchant
	{
		public override string MoneyKey { get { return "aurulite"; } }
	}

	public class GameAtlanteanGlassMerchant : GameItemCurrencyMerchant
	{
		public override string MoneyKey { get { return "atlanteanglass"; } }
	}

	public class GameDragonMerchant : GameItemCurrencyMerchant
	{
		public override string MoneyKey { get { return "dragonscales"; } }
	}
	/*
		// checks for achievement completion at realm level
		public class GameAtlasMerchant : GameItemCurrencyMerchant
		{
			public override string MoneyKey { get; } = ServerProperties.Properties.ALT_CURRENCY_ID; // remember to set this in server properties

			public override void OnPlayerBuy(GamePlayer player, int itemSlot, int number)
			{
				if (TryHandleBuybackPurchase(player, itemSlot, number))
					return;

				if (m_moneyItem == null || m_moneyItem.Item == null)
					return;
				//Get the template
				int pagenumber = itemSlot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
				int slotnumber = itemSlot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;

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
						player.Out.SendMessage($"You have not defeated {mobRequirement} at least once, and will be charged twice the normal rate for the purchase.", eChatType.CT_Merchant,eChatLoc.CL_SystemWindow);
						totalValue *= 2;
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

		// checks for achievement completion at account level
		public class AtlasAchievementMerchant : GameItemCurrencyMerchant
		{
			public override string MoneyKey { get; } = ServerProperties.Properties.ALT_CURRENCY_ID; // remember to set this in server properties

			public override void OnPlayerBuy(GamePlayer player, int item_slot, int number)
			{
				if (TryHandleBuybackPurchase(player, item_slot, number))
					return;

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
						player.Out.SendMessage($"You have not defeated {mobRequirement} at least once, and will be charged twice the normal rate for the purchase.", eChatType.CT_Merchant,eChatLoc.CL_SystemWindow);
						totalValue *= 2;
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
		public class L20RewardsMerchant : GameItemCurrencyMerchant
		{
			public override string MoneyKey { get { return "L20RewardToken"; } }
		}

		public class L25RewardsMerchant : GameItemCurrencyMerchant
		{
			public override string MoneyKey { get { return "L25RewardToken"; } }
		}

		public class L30RewardsMerchant : GameItemCurrencyMerchant
		{
			public override string MoneyKey { get { return "L30RewardToken"; } }
		}

		public class L35RewardsMerchant : GameItemCurrencyMerchant
		{
			public override string MoneyKey { get { return "L35RewardToken"; } }
		}

		public class L40RewardsMerchant : GameItemCurrencyMerchant
		{
			public override string MoneyKey { get { return "L40RewardToken"; } }
		}
	*/

}
