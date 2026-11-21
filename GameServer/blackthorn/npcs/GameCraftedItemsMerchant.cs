using Discord;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.PerformanceStatistics;
using DOL.Language;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;

namespace Blackthorn.GS
{  

    /// <summary>
    /// Enhanced MerchantTradeItems that supports stock tracking and filtering
    /// </summary>
    public class StockTrackingMerchantTradeItems : MerchantTradeItems
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// Cache for stock counts to avoid database hits
        /// Key: "page_slot_itemTemplateId", Value: stock count
        /// </summary>
        private readonly Dictionary<string, int> _stockCache = new Dictionary<string, int>();
        
        /// <summary>
        /// Lock for thread-safe cache operations
        /// </summary>
        private readonly object _cacheLock = new object();
        
        /// <summary>
        /// Flag to track if cache has been loaded
        /// </summary>
        private bool _cacheLoaded = false;

        public StockTrackingMerchantTradeItems(string itemsListId) : base(itemsListId)
        {
        }


     
        public StockTrackingMerchantTradeItems ParentList
        {
            get;
            set;
        }

        /// <summary>
        /// Gets items in a page with optional filtering
        /// </summary>
        /// <param name="page">Page number</param>
        /// <param name="player">Player to filter for (optional)</param>
        /// <param name="wearableOnly">If true, only show items the player can wear</param>
        /// <returns>Dictionary of items</returns>
        public Dictionary<int, MerchantRow> GetItemsInPage(int page, GamePlayer player = null, bool wearableOnly = false)
        {
            var originalItems = base.GetItemsInPage(page);
            
            if (player == null || !wearableOnly)
            {
                return originalItems;
            }

            // Filter items to only show wearable ones
            var filteredItems = new Dictionary<int, MerchantRow>();
            foreach (var entry in originalItems)
            {
                var template = entry.Value.DbItemTemplate;
                if (template != null && GameServer.ServerRules.CheckAbilityToUseItem(player, template))
                {
                    filteredItems.Add(entry.Key, entry.Value);
                }
            }

            return filteredItems;
        }

        /// <summary>
        /// Gets the stock count for an item from cache
        /// </summary>
        /// <param name="page">Page number</param>
        /// <param name="slot">Slot position</param>
        /// <param name="itemTemplateId">Item template ID</param>
        /// <returns>Stock count</returns>
        public int GetStockCount(string name)
        {
            int sum = MerchantItems.Where(A => A.DbItemTemplate.Name == name).Sum(a => a.DbMerchantItem.StockCount);
   
            return MerchantItems.Where(A => A.DbItemTemplate.Name == name).Sum(a => a.DbMerchantItem.StockCount);
        }
         

        /// <summary>
        /// Checks if an item is in stock
        /// </summary>
        /// <param name="page">Page number</param>
        /// <param name="slot">Slot position</param>
        /// <param name="itemTemplateId">Item template ID</param>
        /// <returns>True if in stock</returns>
        public bool IsInStock(string name)
        {
            return GetStockCount(name) > 0;
        }

        /// <summary>
        /// Decreases stock count by one efficiently
        /// </summary>
        /// <param name="page">Page number</param>
        /// <param name="slot">Slot position</param>
        /// <param name="itemTemplateId">Item template ID</param>
        /// <returns>True if successfully decremented</returns>
        public bool DecrementStock(int page, int slot, string itemTemplateId)
        {
            try
            {

                if (itemTemplateId.Contains("#"))
                {
                    //For unique items, their id is bow#389hjsaf. and they have their own merchantitem record, so when removing the stock, delete the merchantitem record
                    var uniqueItem = DOLDB<DbMerchantItem>.SelectObject(
                                    DB.Column("ItemListID").IsEqualTo(ItemsListID)
                                    .And(DB.Column("ItemTemplateID").IsEqualTo(itemTemplateId)));
                    if (uniqueItem != null)
                    {
                        GameServer.Database.DeleteObject(uniqueItem);
                    }
                    log.Info($"Decremented uniqueItem stock {uniqueItem.ItemTemplateID}");

                    MerchantItems.RemoveAll(a => a.DbMerchantItem.ItemTemplateID == itemTemplateId);

                    return true;
                }
                lock (_cacheLock)
                {
                    // Get current stock from cache
                    MerchantRow row = MerchantItems.FirstOrDefault(a => a.DbItemTemplate.Id_nb == itemTemplateId);
                    int currentStock = row.DbMerchantItem.StockCount;

                    log.Info($"decrementing stock currently {currentStock} for {itemTemplateId}");
                    if (currentStock > 0)
                    {
                        int newStock = currentStock - 1;
                        

                        row.DbMerchantItem.StockCount = newStock;
                        row.DbMerchantItem.Dirty = true;
                        GameServer.Database.SaveObject(row.DbMerchantItem);

                        /*
                        var merchantItem = DOLDB<DbMerchantItem>.SelectObject(
                                    DB.Column("ItemListID").IsEqualTo(ItemsListID)
                                    .And(DB.Column("PageNumber").IsEqualTo(page))
                                    .And(DB.Column("SlotPosition").IsEqualTo(slot))
                                    .And(DB.Column("ItemTemplateID").IsEqualTo(itemTemplateId)));*/


                        return true;
                    }
                    
                    return false;
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error decrementing stock for item {itemTemplateId}: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Gets all items with their stock counts [itemNAme, count]
        /// </summary>
        /// <returns>Dictionary of items with stock information</returns>
        public Dictionary<string, int> GetAllStockCounts()
        {
            var stockCounts = new Dictionary<string, int>();
            
            try
            {
                /*
                 * 
            string baseIdNb = itemTemplateId;
            if (baseIdNb.Contains("#"))
            {
                baseIdNb = baseIdNb.Split('#')[0];
            }
            return MerchantItems.Where(A => A.DbItemTemplate.Id_nb == baseIdNb).Sum(a => a.DbMerchantItem.StockCount);
                */
                lock (_cacheLock)
                {
                    /*
                    foreach (var kvp in _stockCache)
                    {
                        // Extract itemTemplateId from cache key (format: "page_slot_itemTemplateId")
                        string[] parts = kvp.Key.Split('_');
                        if (parts.Length >= 3)
                        {
                            string itemTemplateId = string.Join("_", parts, 2, parts.Length - 2);
                            stockCounts[itemTemplateId] = kvp.Value;
                        }
                    }*/
                    foreach (var rowGrp in GetAllMerchantData().GroupBy(a => a.DbItemTemplate.Name))
                    {
                        stockCounts[rowGrp.Key] = rowGrp.Sum(a => a.DbMerchantItem.StockCount);// MerchantItems.Where(A => A.DbItemTemplate.Name == row.Key).Sum(a => a.DbMerchantItem.StockCount);

                    }
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error getting all stock counts: {ex.Message}");
            }

            return stockCounts;
        }
    }

    /// <summary>
    /// A merchant that creates a dynamic copy of its trade items and removes items when purchased
    /// </summary>
    public class GameCraftedItemsMerchant : GameMerchant
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        /// <summary>
        /// The dynamic trade items for this merchant
        /// </summary>
        private StockTrackingMerchantTradeItems _dynamicTradeItems;

        /// <summary>
        /// Player's current filter state (wearable only vs all items)
        /// </summary>
        private readonly Dictionary<string, bool> _playerFilterStates = new Dictionary<string, bool>();

        public override bool AddToWorld()
        {
            if (base.AddToWorld())
            {
                CreateDynamicMerchantList();
                return true;
            }
            return false;
        }

        /// <summary>
        /// Create or load the dynamic merchant list
        /// </summary>
        private void CreateDynamicMerchantList()
        {
            try
            {
                if (string.IsNullOrEmpty(this.InternalID))
                    return;

                string dynamicListID = this.InternalID + "_dynamic";
                
                // Check if dynamic list already exists
                var existingItems = DOLDB<DbMerchantItem>.SelectObjects(DB.Column("ItemListID").IsEqualTo(dynamicListID));
                
                if (existingItems.Count > 0)
                {
                    // Dynamic list exists, load it
                    _dynamicTradeItems = new StockTrackingMerchantTradeItems(dynamicListID);
                    log.Info($"Loaded existing dynamic merchant list for {this.Name} with {existingItems.Count} items");
                }
                else if (this.TradeItems != null)
                {
                    // Dynamic list doesn't exist, create it by duplicating the current trade items
                    _dynamicTradeItems = new StockTrackingMerchantTradeItems(dynamicListID);
                    DuplicateTradeItems(this.TradeItems, _dynamicTradeItems);
                    log.Info($"Created new dynamic merchant list for {this.Name}");
                }
                else
                {
                    log.Warn($"No trade items found for {this.Name}, cannot create dynamic list");
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error creating dynamic merchant list for {this.Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Duplicates items from source trade items to target trade items
        /// </summary>
        /// <param name="sourceTradeItems">Source merchant trade items</param>
        /// <param name="targetTradeItems">Target merchant trade items</param>
        private void DuplicateTradeItems(MerchantTradeItems sourceTradeItems, StockTrackingMerchantTradeItems targetTradeItems)
        {
            try
            {
                // Get all items from the source trade items
                var allSourceItems = sourceTradeItems.GetAllItems();
                
                /*
                foreach (var kvp in allSourceItems)
                {
                    int slotPosition = (int)entry.Key;
                    DbItemTemplate itemTemplate = (DbItemTemplate)entry.Value;
                    
                    if (itemTemplate != null)
                    {
                        // Calculate page and slot from position
                        int page = slotPosition / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
                        int slot = slotPosition % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
                        
                        // Create database entry for the duplicated item
                        var merchantItem = new DbMerchantItem();
                        merchantItem.ItemListID = targetTradeItems.ItemsListID;
                        merchantItem.ItemTemplateID = itemTemplate.Id_nb;
                        merchantItem.PageNumber = page;
                        merchantItem.SlotPosition = slot;
                        merchantItem.StockCount = 5; // Default stock count
                        
                        GameServer.Database.AddObject(merchantItem);
                    }
                }
                */
                log.Info($"Duplicated {allSourceItems.Count} items to dynamic merchant list {targetTradeItems.ItemsListID}");
            }
            catch (Exception ex)
            {
                log.Error($"Error duplicating trade items : {ex.Message}");
            }
        }

        /// <summary>
        /// Gets items that exist in the original merchant list but not in the dynamic list
        /// </summary>
        /// <returns>List of missing item templates</returns>
        private List<DbItemTemplate> GetMissingItems()
        {
            var missingItems = new List<DbItemTemplate>();
            
            try
            {
                if (this.TradeItems == null || string.IsNullOrEmpty(this.InternalID))
                    return missingItems;

                string originalListID = this.TradeItems.ItemsListID;
                string dynamicListID = this.InternalID + "_dynamic";

                // Get all items from original merchant list via database
                var originalMerchantItems = GameServer.Database.SelectObjects<DbMerchantItem>(
                    DB.Column("ItemListID").IsEqualTo(originalListID));

                // Get all items from dynamic merchant list via database
                var dynamicMerchantItems = GameServer.Database.SelectObjects<DbMerchantItem>(
                    DB.Column("ItemListID").IsEqualTo(dynamicListID));

                // Create a set of dynamic item template IDs for quick lookup
                var dynamicItemIds = new HashSet<string>();
                foreach (var dynamicItem in dynamicMerchantItems)
                {
                    if (!string.IsNullOrEmpty(dynamicItem.ItemTemplateID))
                        dynamicItemIds.Add(dynamicItem.ItemTemplateID);
                }

                // Find items in original that are not in dynamic
                foreach (var originalItem in originalMerchantItems)
                {
                    if (!string.IsNullOrEmpty(originalItem.ItemTemplateID) && 
                        !dynamicItemIds.Contains(originalItem.ItemTemplateID))
                    {
                        // Get the item template from database
                        var itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(originalItem.ItemTemplateID);
                        if (itemTemplate != null)
                        {
                            missingItems.Add(itemTemplate);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error getting missing items for {this.Name}: {ex.Message}");
            }

            return missingItems;
        }

        public override void SendMerchantWindow(GamePlayer player)
        {
             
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

            TurnTo(player, 10000);
            
            if (_dynamicTradeItems == null)
            {
                CreateDynamicMerchantList();
            }

            // Initialize filter state if not set
            // Autonomous bots do not use the merchant chat filter. Do not retain every
            // bot name in this merchant instance's long-lived state dictionary.
            if (player is not DOL.GS.Bots.BotPlayer && !_playerFilterStates.ContainsKey(player.Name))
            {
                _playerFilterStates[player.Name] = true; // Default to wearable only
            }

            // Check for missing items and inform the player
            var missingItems = GetMissingItems();
            if (missingItems.Count > 0)
            {
                if (missingItems.Count == 1)
                {
                    player.Out.SendMessage($"I'm currently out of stock of: {missingItems[0].Name}", 
                        eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
                }
                else if (missingItems.Count <= 5)
                {
                    var itemNames = string.Join(", ", missingItems.Select(item => item.Name));
                    player.Out.SendMessage($"I'm currently out of stock of: {itemNames}", 
                        eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
                }
                else
                {
                    player.Out.SendMessage($"I'm currently out of stock of {missingItems.Count} items. " +
                        "Some of my popular items have been sold out!", 
                        eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
                }
            }
            else
            {
                player.Out.SendMessage("I have all my regular items in stock!", 
                    eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
            }

            // Show filter information
            bool wearableOnly = player is DOL.GS.Bots.BotPlayer || _playerFilterStates[player.Name];
            if (wearableOnly)
            {
                player.Out.SendMessage("Showing items you can wear. Say 'view all' to see everything.", 
                    eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
            }
            else
            {
                player.Out.SendMessage("Showing all items. Say 'view wearable' to see only items you can wear.", 
                    eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
            }
            
            // Show the dynamic merchant list
            ShowDynamicMerchantList(player);
            
            return true;
        }

        /// <summary>
        /// Handle player text for filter commands
        /// </summary>
        /// <param name="source">The source of the text</param>
        /// <param name="text">The text said</param>
        /// <returns>True if handled</returns>
        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (source is GamePlayer player)
            {
                string lowerText = text.ToLower();
                
                if (lowerText.Contains("view all"))
                {
                    if (player is not DOL.GS.Bots.BotPlayer)
                        _playerFilterStates[player.Name] = false;
                    player.Out.SendMessage("Now showing all items.", eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
                    ShowDynamicMerchantList(player);
                    return true;
                }
                else if (lowerText.Contains("view wearable"))
                {
                    if (player is not DOL.GS.Bots.BotPlayer)
                        _playerFilterStates[player.Name] = true;
                    player.Out.SendMessage("Now showing only items you can wear.", eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
                    ShowDynamicMerchantList(player);
                    return true;
                }
            }
            
            return base.WhisperReceive(source, text);
        }

        public bool HasItemInStock(DbItemTemplate item)
        {
            return _dynamicTradeItems.IsInStock(item.Name);
        }

        /// <summary>
        /// Shows the dynamic merchant list to the player
        /// </summary>
        /// <param name="player">The player to show items to</param>
        private void ShowDynamicMerchantList(GamePlayer player)
        {
           
        }

        public override DbItemTemplate GetItem(GamePlayer player, byte pageNumber, eMerchantWindowSlot slot)
        {
            if (IsPlayerInBuybackMode(player))
                return base.GetItem(player, pageNumber, slot);

            try
            {
                // First check if we have temp properties for this player
                var tempTradeItems = player.TempProperties.GetProperty<MerchantTradeItems>("dynamic_merchant_items");
                if (tempTradeItems != null)
                {
                    // Use the temporary trade items stored in player's temp properties
                    return tempTradeItems.GetItem(pageNumber, slot);
                }
                
                // Fall back to base implementation if no temp properties
                return base.GetItem(player, pageNumber, slot);
            }
            catch (Exception ex)
            {
                log.Error($"Error getting item for {player.Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Called when a player buys an item from this merchant
        /// </summary>
        /// <param name="player">The player making the purchase</param>
        /// <param name="item_slot">slot of the item to be bought</param>
        /// <param name="number">Number to be bought</param>
        public override void OnPlayerBuy(GamePlayer player, int item_slot, int number)
        {
            try
            {
                if (TryHandleBuybackPurchase(player, item_slot, number))
                    return;

                // Get the item template from temp properties first
                int pagenumber = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
                int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
                
                var tempTradeItems = player.TempProperties.GetProperty<MerchantTradeItems>("dynamic_merchant_items");
                var originalTradeItems = player.TempProperties.GetProperty<StockTrackingMerchantTradeItems>("dynamic_merchant_original_items");
                var originalSlotMapping = player.TempProperties.GetProperty<IDictionary>("dynamic_merchant_slot_mapping");
                
                if (tempTradeItems == null || originalTradeItems == null || originalSlotMapping == null)
                {
                    player.Out.SendMessage("No items are currently available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Get the item template from temporary trade items
                DbItemTemplate template = tempTradeItems.GetItem(pagenumber, (eMerchantWindowSlot)slotnumber);
                if (template == null)
                {
                    player.Out.SendMessage("The selected item is no longer available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Find the original slot in the dynamic trade items
                int originalSlot = -1;
                foreach (DictionaryEntry entry in originalSlotMapping)
                {
                    var slotTemplate = entry.Value as DbItemTemplate;
                    if (slotTemplate != null && slotTemplate.Id_nb == template.Id_nb)
                    {
                        originalSlot = (int)entry.Key;
                        break;
                    }
                }

                if (originalSlot == -1)
                {
                    player.Out.SendMessage("The selected item is no longer available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Calculate original page and slot
                int originalPageNumber = originalSlot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
                int originalSlotNumber = originalSlot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;

                // Check if item is in stock using original slot position
                if (!originalTradeItems.IsInStock(template.Name))
                {
                    player.Out.SendMessage("This item is currently out of stock.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Process the purchase (use base merchant logic)
                ProcessItemPurchase(player, template, number);

                // Decrement stock count using original slot position
                originalTradeItems.DecrementStock(originalPageNumber, originalSlotNumber, template.Id_nb);

                // Refresh the merchant window
                ShowDynamicMerchantList(player);

                log.Debug($"{player.Name} bought {template.Name} from dynamic merchant {this.Name}");
            }
            catch (Exception ex)
            {
                log.Error($"Error during player buy from dynamic merchant: {ex.Message}");
                player.Out.SendMessage("An error occurred while processing your purchase.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Processes the item purchase using standard merchant logic
        /// </summary>
        /// <param name="player">The player buying the item</param>
        /// <param name="template">The item template being purchased</param>
        /// <param name="number">Number of items to buy</param>
        private void ProcessItemPurchase(GamePlayer player, DbItemTemplate template, int number)
        {
            // Calculate the amount of items
            int amountToBuy = number;
            if (template.PackSize > 0)
                amountToBuy *= template.PackSize;

            if (amountToBuy <= 0) return;

            // Calculate the value of items
            long totalValue = number * template.Price;

            lock (player.Inventory.Lock)
            {
                // Check if player has enough money
                if (player.GetCurrentMoney() < totalValue)
                {
                    player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, 
                        "GameMerchant.OnPlayerBuy.YouNeed", Money.GetString(totalValue)), 
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                var existingItemIds = player.Inventory.AllItems
                    .Where(invItem => invItem != null)
                    .Select(invItem => invItem.ObjectId)
                    .ToHashSet();
                var item = GameInventoryItem.Create(template);

                // Check if player has inventory space
                if (!player.Inventory.AddTemplate(item, amountToBuy, 
                    eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, 
                        "GameMerchant.OnPlayerBuy.NotInventorySpace"), 
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                foreach (var boughtItem in player.Inventory.AllItems.Where(invItem =>
                    invItem != null
                    && invItem.Id_nb == template.Id_nb
                    && !existingItemIds.Contains(invItem.ObjectId)))
                {
                    DarknessFallsSealEnhancementService.TryApplyMerchantAutoEnhancement(player, boughtItem);
                }

                // Remove money from player
                long moneyBeforePurchase = player.GetCurrentMoney();
                if (!player.RemoveMoney(EMoneySink.MerchantPurchase, template, totalValue))
                {
                    player.Out.SendMessage("Payment failed. Please try again.", 
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                DOL.GS.Services.EconomyGuardService.RecordMerchantPurchase(player, template, totalValue, moneyBeforePurchase, player.GetCurrentMoney());

                // Notify player
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, 
                    "GameMerchant.OnPlayerBuy.Bought", template.Name, Money.GetString(totalValue)), 
                    eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);

                BTPlayer btPlayer = player as BTPlayer;
                btPlayer.OnDoAction(EPlayerAction.BuyItemFromMerchant, new BuyItemFromMerchantEventArgs(item, amountToBuy));
                // Log the transaction
                InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, template, amountToBuy);
                InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, totalValue);
            }
        }

        /// <summary>
        /// Gets the examine messages for this merchant
        /// </summary>
        /// <param name="player">The player examining the merchant</param>
        /// <returns>List of examine messages</returns>
        public override IList GetExamineMessages(GamePlayer player)
        {
            IList list = base.GetExamineMessages(player);
            
            if (_dynamicTradeItems != null)
            {
                var allItems = _dynamicTradeItems.GetAllItems();
                var stockCounts = _dynamicTradeItems.GetAllStockCounts();
                
                int totalStock = stockCounts.Values.Sum();
                int outOfStock = stockCounts.Count(kvp => kvp.Value == 0);
                
                list.Add($"I currently have {totalStock} items in stock across {allItems.Count} different items.");
                if (outOfStock > 0)
                {
                    list.Add($"{outOfStock} items are currently out of stock.");
                }
            }
            else
            {
                list.Add("I don't have any items in stock right now.");
            }
            
            list.Add("Right-click to see what I have available.");
            list.Add("Say 'view all' to see all items or 'view wearable' to see only items you can wear.");
            
            return list;
        }
    }
}
