using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace Blackthorn.GS
{
    /// <summary>
    /// A merchant that creates a dynamic copy of its trade items and removes items when purchased
    /// </summary>
    public class GameCraftedItemsMerchant : GameMerchant
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        /// <summary>
        /// The dynamic trade items for this merchant
        /// </summary>
        private MerchantTradeItems _dynamicTradeItems;
 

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
                Console.WriteLine($" CreateDynamicMerchantList {m_tradeItems?.ItemsListID}");
                if (string.IsNullOrEmpty(this.InternalID))
                    return;

                string dynamicListID = this.InternalID + "_dynamic";
                
                // Check if dynamic list already exists
                var existingItems = DOLDB<DbMerchantItem>.SelectObjects(DB.Column("ItemListID").IsEqualTo(dynamicListID));
                
                if (existingItems.Count > 0)
                {
                    Console.WriteLine($" exist o 0");
                    // Dynamic list exists, load it
                    _dynamicTradeItems = new MerchantTradeItems(dynamicListID);
                    log.Info($"Loaded existing dynamic merchant list for {this.Name} with {existingItems.Count} items");
                }
                else if (this.TradeItems != null)
                {
                    // Dynamic list doesn't exist, create it by duplicating the current trade items
                    Console.WriteLine($"No tradeitems");
                    _dynamicTradeItems = new MerchantTradeItems(dynamicListID);
                    DuplicateTradeItems(this.TradeItems, _dynamicTradeItems);
                    log.Info($"Created new dynamic merchant list for {this.Name}");
                }
                else
                {
                    Console.WriteLine($" ugh");
                    log.Warn($"No trade items found for {this.Name}, cannot create dynamic list");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($" ugeeeeh");
                log.Error($"Error creating dynamic merchant list for {this.Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Duplicates items from source trade items to target trade items
        /// </summary>
        /// <param name="sourceTradeItems">Source merchant trade items</param>
        /// <param name="targetTradeItems">Target merchant trade items</param>
        private void DuplicateTradeItems(MerchantTradeItems sourceTradeItems, MerchantTradeItems targetTradeItems)
        {
            try
            {
                // Get all items from the source trade items
                var allSourceItems = sourceTradeItems.GetAllItems();
                
                foreach (DictionaryEntry entry in allSourceItems)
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
                        
                        GameServer.Database.AddObject(merchantItem);
                    }
                }
                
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
            
            // Show the dynamic merchant list
            ShowDynamicMerchantList(player);
            
            return true;
        }

        /// <summary>
        /// Shows the dynamic merchant list to the player
        /// </summary>
        /// <param name="player">The player to show items to</param>
        private void ShowDynamicMerchantList(GamePlayer player)
        {
            try
            {
                if (_dynamicTradeItems == null)
                {
                    player.Out.SendMessage("I don't have any items available right now.", 
                        eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Send the merchant window with the dynamic trade items
                player.Out.SendMerchantWindow(_dynamicTradeItems, eMerchantWindowType.Normal);

                // Send a message to the player
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, 
                    "GameMerchant.GetExamineMessages.BuyItemsFor", this.Name, "gold"), 
                    eChatType.CT_Say, eChatLoc.CL_ChatWindow);

                log.Debug($"Showed dynamic merchant list to {player.Name}");
            }
            catch (Exception ex)
            {
                log.Error($"Error showing dynamic merchant list to {player.Name}: {ex.Message}");
                player.Out.SendMessage("I'm having trouble accessing my inventory right now.", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
                if (_dynamicTradeItems == null)
                {
                    player.Out.SendMessage("No items are currently available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Calculate page and slot
                int pagenumber = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
                int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;

                // Get the item template
                DbItemTemplate template = _dynamicTradeItems.GetItem(pagenumber, (eMerchantWindowSlot)slotnumber);
                if (template == null)
                {
                    player.Out.SendMessage("The selected item is no longer available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Process the purchase (use base merchant logic)
                ProcessItemPurchase(player, template, number);

                // Remove the item from the dynamic merchant list
                RemoveItemFromDynamicList(pagenumber, slotnumber, template.Id_nb);
                player.Out.SendMerchantWindow(_dynamicTradeItems, eMerchantWindowType.Normal);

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

                // Check if player has inventory space
                if (!player.Inventory.AddTemplate(GameInventoryItem.Create(template), amountToBuy, 
                    eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, 
                        "GameMerchant.OnPlayerBuy.NotInventorySpace"), 
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Remove money from player
                if (!player.RemoveMoney(totalValue))
                {
                    player.Out.SendMessage("Payment failed. Please try again.", 
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Notify player
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, 
                    "GameMerchant.OnPlayerBuy.Bought", template.Name, Money.GetString(totalValue)), 
                    eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);

                // Log the transaction
                InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, template, amountToBuy);
                InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, totalValue);
            }
        }

        /// <summary>
        /// Removes an item from the dynamic merchant list
        /// </summary>
        /// <param name="page">The page number</param>
        /// <param name="slot">The slot number</param>
        /// <param name="itemTemplateId">The item template ID</param>
        private void RemoveItemFromDynamicList(int page, int slot, string itemTemplateId)
        {
            try
            {
                // Remove from database
                var merchantItem = DOLDB<DbMerchantItem>.SelectObject(
                    DB.Column("ItemListID").IsEqualTo(_dynamicTradeItems.ItemsListID)
                    .And(DB.Column("PageNumber").IsEqualTo(page))
                    .And(DB.Column("SlotPosition").IsEqualTo(slot))
                    .And(DB.Column("ItemTemplateID").IsEqualTo(itemTemplateId)));

                if (merchantItem != null)
                {
                    GameServer.Database.DeleteObject(merchantItem);
                }

                // Remove from memory (this will trigger a reload from database next time)
                _dynamicTradeItems.RemoveTradeItem(page, (eMerchantWindowSlot)slot);

                log.Debug($"Removed item {itemTemplateId} from dynamic merchant list at page {page}, slot {slot}");
            }
            catch (Exception ex)
            {
                log.Error($"Error removing item from dynamic merchant list: {ex.Message}");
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
                list.Add($"I currently have {allItems.Count} items for sale.");
            }
            else
            {
                list.Add("I don't have any items in stock right now.");
            }
            
            list.Add("Right-click to see what I have available.");
            list.Add("Items I sell are removed from my inventory once purchased.");
            
            return list;
        }
    }
} 