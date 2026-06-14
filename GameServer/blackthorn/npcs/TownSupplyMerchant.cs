using Discord;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.GameEvents;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.PerformanceStatistics;
using DOL.GS.Quests;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;
using DOL.Language;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    /// <summary>
    /// A merchant that creates a dynamic copy of its trade items and removes items when purchased
    /// </summary>
    public class TownSupplyMerchant : GameMerchant
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        static List<(DbCraftedItem craftedItem, DbItemTemplate item)> allCraftedItems = null;
        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            var allDbCraftedItems = GameServer.Database.SelectAllObjects<DbCraftedItem>().ToList();
            allCraftedItems = new List<(DbCraftedItem craftedItem, DbItemTemplate item)>();
            foreach (var craftedItem in allDbCraftedItems)
            {
                DbItemTemplate item = GameServer.Database.FindObjectByKey<DbItemTemplate>(craftedItem.Id_nb);
                if (item != null)
                {
                    allCraftedItems.Add((craftedItem, item));
                }
            }

        } 
        /// <summary>
        /// Player's current filter state (wearable only vs all items)
        /// </summary>
        private readonly Dictionary<string, bool> _playerFilterStates = new Dictionary<string, bool>();


        public StockTrackingMerchantTradeItems StockTradeItems
        {
            get
            {
                return TradeItems as StockTrackingMerchantTradeItems;
            }
        }

        public override bool AddToWorld()
        {
            if (base.AddToWorld())
            {
                CreateDynamicMerchantList();
                CalculateLowestStockItems();
                return true;
            }
            return false;
        }

        public override void LoadTemplate(INpcTemplate template, bool forceRefresh = false)
        {
            base.LoadTemplate(template);

            if (template != null && string.IsNullOrEmpty(template.ItemsListTemplateID) == false)
            {
                TradeItems = new StockTrackingMerchantTradeItems(template.ItemsListTemplateID);
            }
        }

        public void ClearChat(GamePlayer player)
        {
            GameObject obj = player.TargetObject;
            player.Out.SendChangeTarget(player);
            player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_PopupWindow);
            player.Out.SendChangeTarget(obj);
        }
        public List<DbItemTemplate> GetItemQuestsApplicableForPlayer(GamePlayer player)
        { 
            List<DbItemTemplate> items = new List<DbItemTemplate>();
            if (LowestStockItems == null) return items;
            foreach (var kvp in LowestStockItems)
            {
                var craftItem = allCraftedItems.FirstOrDefault(a => a.item.Name == kvp.Key.Name).craftedItem;
                if (craftItem == null)
                {
                    continue;
                }
                int playerSkill = player.GetCraftingSkillValue((eCraftingSkill)craftItem.CraftingSkillType);
                int requiredSkill = craftItem.CraftingLevel;
                if (playerSkill >= requiredSkill - 30 && playerSkill <= requiredSkill + 30)
                {
                    items.Add(kvp.Key);
                }
                else
                {
                    //Console.WriteLine($"Player has {playerSkill}, needs {requiredSkill} of {(eCraftingSkill)craftItem.CraftingSkillType}");
                }
            }
            return items;
        }
        public override eQuestIndicator GetQuestIndicator(GamePlayer player)
        {
            var applicableQuests = GetItemQuestsApplicableForPlayer(player);
            if (applicableQuests.Count > 0)
            {
                return eQuestIndicator.Available;
            }
            return base.GetQuestIndicator(player);
        }

        public void Reset(GamePlayer player)
        {
            string cacheKey = $"dynamic_merchant_items_{InternalID}";
            player.TempProperties.RemoveProperty(cacheKey);
            TradeItems = null;
            string id = this.InternalID + "_townsupply2";
            GameServer.Database.ExecuteNonQuery($"delete from merchantitem where ItemListID = '{GameServer.Database.Escape(id)}'");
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

                eRealm realm = this.CurrentRegionID switch
                {
                    10 => eRealm.Albion, //camelot
                    239 => eRealm.Albion,
                    101 => eRealm.Midgard, //jord
                    240 => eRealm.Midgard,
                    201 => eRealm.Hibernia, //tnn
                    241 => eRealm.Hibernia,
                    _ => eRealm.None
                };
                if (realm == eRealm.None)
                {
                    log.Error($"Cant create town supply merchant list in {this.CurrentRegionID}");
                    return;
                }
                /*List<DbMob> npcsNear = GameServer.Database.SelectObjectsRaw<DbMob>($"Region = {CurrentRegionID} and Realm = 0 and SQRT(POW(X - {X}, 2) + POW(Y - {Y}, 2)) <= {30000}").ToList();
                int avgLevel = (int)npcsNear.Average(a => a.Level);
                Console.WriteLine($"Average level near {this.Name} is {avgLevel}");*/

                string dynamicListID = this.InternalID + "_townsupply2";

                // Check if dynamic list already exists
                var existingItems = DOLDB<DbMerchantItem>.SelectObjects(DB.Column("ItemListID").IsEqualTo(dynamicListID));

                if (existingItems.Count > 0)
                {
                    // Dynamic list exists, load it
                    TradeItems = new StockTrackingMerchantTradeItems(dynamicListID);
                    log.Info($"Loaded existing dynamic merchant list for {this.Name} with {existingItems.Count} items");
                }
                else
                {
                    // Dynamic list doesn't exist, create it from crafted items
                    TradeItems = new StockTrackingMerchantTradeItems(dynamicListID);
                    CreateMerchantListFromCraftedItems(StockTradeItems, dynamicListID, realm);
                    TradeItems.LoadMerchantData();
                    log.Info($"Created new dynamic merchant list for {this.Name} based on crafted items");
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error creating dynamic merchant list for {this.Name}: {ex.Message}");
            }
        }
        public Dictionary<DbItemTemplate, int> LowestStockItems
        {
            get;
            set;
        } = new Dictionary<DbItemTemplate, int>();
        public void CalculateLowestStockItems()
        {
            if (StockTradeItems == null)
            {
                return;
            }
            LowestStockItems = new Dictionary<DbItemTemplate, int>();
            Dictionary<string, int> stockCounts = StockTradeItems.GetAllStockCounts();
            List<DbItemTemplate> merchantItems = StockTradeItems.GetAllItems();

            LowestStockItems = new Dictionary<DbItemTemplate, int>();
            foreach (var kvp in stockCounts.OrderBy(a => a.Value).Take(5))
            {
                if (kvp.Value >= 2) continue;
                var item = merchantItems.FirstOrDefault(a => a.Name == kvp.Key);
                if (item == null) continue;
                LowestStockItems.Add(item, kvp.Value);
            }
        }
        /// <summary>
        /// Creates the merchant list from crafted items within level range
        /// </summary>
        /// <param name="targetTradeItems">The trade items list to populate</param>
        /// <param name="avgLevel">The average level to base the range on</param>
        private void CreateMerchantListFromCraftedItems(StockTrackingMerchantTradeItems targetTradeItems, string newListId, eRealm realm)
        {
            if (allCraftedItems == null)
            {
                OnScriptLoaded(null, null, null);
            }
            try
            {
                // Get crafted items within level range (avgLevel +/- 15)
                int minLevel = Level;
                int maxLevel = Level + Properties.TOWN_SUPPLY_MERCHANT_LEVEL_RANGE;

                var suitableCraftedItems = new List<(DbCraftedItem, DbItemTemplate)>();

                foreach (var craftedItem in allCraftedItems)
                {
                    // Get the item template for this crafted item
                    var itemTemplate = craftedItem.item;
                    bool isValid = true;
                    if (itemTemplate != null)
                    {
                        isValid = this.GuildName switch
                        {
                            "Armor Merchant" => GlobalConstants.IsArmor(itemTemplate.Object_Type),
                            "Weapon Merchant" => GlobalConstants.IsWeapon(itemTemplate.Object_Type) && (eObjectType)itemTemplate.Object_Type != eObjectType.Shield,
                            "Shield Merchant" => (eObjectType)itemTemplate.Object_Type == eObjectType.Shield,
                            "Bow Merchant" => (eObjectType)itemTemplate.Object_Type == eObjectType.CompositeBow || (eObjectType)itemTemplate.Object_Type == eObjectType.Fired || (eObjectType)itemTemplate.Object_Type == eObjectType.RecurveBow || (eObjectType)itemTemplate.Object_Type == eObjectType.Crossbow || (eObjectType)itemTemplate.Object_Type == eObjectType.Longbow,
                            "Bows Merchant" => (eObjectType)itemTemplate.Object_Type == eObjectType.CompositeBow || (eObjectType)itemTemplate.Object_Type == eObjectType.Fired || (eObjectType)itemTemplate.Object_Type == eObjectType.RecurveBow || (eObjectType)itemTemplate.Object_Type == eObjectType.Crossbow || (eObjectType)itemTemplate.Object_Type == eObjectType.Longbow,
                            _ => true
                        };
                    }
                    if (itemTemplate.Name.Contains("bow") || itemTemplate.Id_nb.Contains("bow"))
                    {
                        eObjectType t = (eObjectType)itemTemplate.Object_Type;
                    }
                    if (isValid && itemTemplate != null && itemTemplate.Level >= minLevel && itemTemplate.Level <= maxLevel && itemTemplate.Realm == (int)realm)
                    {
                        suitableCraftedItems.Add((craftedItem.craftedItem, itemTemplate));
                    }
                   // suitableCraftedItems.Add((craftedItem.craftedItem, itemTemplate));
                }


                // Add items to the merchant list
                int slotPosition = 0;
                //foreach (var (craftedItem, itemTemplate) in suitableCraftedItems.OrderBy(a => a.Item2.Object_Type).ThenBy(a => a.Item2.Item_Type))
                foreach (var (craftedItem, itemTemplate) in suitableCraftedItems.OrderBy(a => a.Item2.Level).ThenBy(a => a.Item2.Object_Type))
                {
                    // var itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(craftedItem.Id_nb);
                    if (itemTemplate != null)
                    {
                        // Calculate page and slot from position
                        int page = slotPosition / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
                        int slot = slotPosition % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;

                        // Check if there's already a merchant item in this slot/position
                        var existingItem = GameServer.Database.SelectObjects<DbMerchantItem>(
                            DB.Column("ItemListID").IsEqualTo(newListId)
                            .And(DB.Column("PageNumber").IsEqualTo(page))
                            .And(DB.Column("SlotPosition").IsEqualTo(slot))
                        ).FirstOrDefault();

                        if (existingItem != null)
                        {
                            // Add to existing stock
                           // existingItem.StockCount += 5;
                           // GameServer.Database.SaveObject(existingItem);
                        }
                        else
                        {
                            // Create new database entry for the merchant item
                            var merchantItem = new DbMerchantItem();
                            merchantItem.ItemListID = newListId;
                            merchantItem.ItemTemplateID = itemTemplate.Id_nb;
                            merchantItem.PageNumber = page;
                            merchantItem.SlotPosition = slot;
                            merchantItem.StockCount = Util.Random(0 , 5); // Default stock count

                            this.TradeItems.AddTradeItem(new MerchantRow()
                            {
                                DbItemTemplate = itemTemplate,
                                DbMerchantItem = merchantItem
                            });
                            GameServer.Database.AddObject(merchantItem);
                        }
                        slotPosition++;
                    }
                }


                log.Info($"Added {suitableCraftedItems.Count} crafted items to dynamic merchant list {targetTradeItems.ItemsListID}");
            }
            catch (Exception ex)
            {
                log.Error($"Error creating merchant list from crafted items: {ex.Message}");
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


                StockTrackingMerchantTradeItems stocktradeItems = TradeItems as StockTrackingMerchantTradeItems;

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

            if (TradeItems == null)
            {
                CreateDynamicMerchantList();
            } 

            // Initialize filter state if not set
            if (!_playerFilterStates.ContainsKey(player.Name))
            {
                _playerFilterStates[player.Name] = true; // Default to wearable only
            }

            var playerQuests = GetItemQuestsApplicableForPlayer(player);
            if (playerQuests.Count > 0)
            {
                ClearChat(player);
                string msg = $"Hello, {player.Name}!\nI'm running low on stock for the following items: \n";
                foreach (var item in playerQuests)
                {
                    msg += $"{item.Name}\n";
                }
                msg += $"\n I've got a little reward for you if you can craft some (at least 97% quality) and hand them to me! be fast though, someone else might beat you to it!";
                if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
                {
                    msg += $"\nGAMEMASTER:\n[reset list]";
                }
                SayTo(player, msg);

            } else if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
            {
                string msg = "\nGAMEMASTER:\n[reset list]";
                SayTo(player, msg);
            }

            player.Out.SendMessage("Showing items you can wear.",
                eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);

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

                if (lowerText.Contains("view wearable"))
                {
                    _playerFilterStates[player.Name] = true;
                    player.Out.SendMessage("Now showing only items you can wear.", eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
                    ShowDynamicMerchantList(player);
                    return true;
                }
                else if (lowerText == "reset list" && player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
                {
                    player.Out.SendMessage($"Resetting  town supply merchant", eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
                    this.Reset(player);
                    return true;
                }
                else if (lowerText == "resetall" && player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
                {
                    var nearby = this.GetNPCsInRadius(2000).Where(a => a is TownSupplyMerchant).ToList();
                    player.Out.SendMessage($"Resetting {nearby.Count} town supply merchants", eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
                    foreach (var npc in nearby)
                    {
                        (npc as TownSupplyMerchant).Reset(player);
                    }
                    return true;
                } else if (lowerText == "reload merchant data")
                {
                    TradeItems.LoadMerchantData();
                    player.Out.SendMessage($"Merchantdata reloaded ({TradeItems.ItemsListID}), merchant has {TradeItems.GetAllMerchantData().Count} items", eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
                    return true;
                }
                else if (lowerText == "buff" && player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
                {
                    GiveBuff(player as BTPlayer, eCraftingSkill.ArmorCrafting);
                    return true;
                }


                //GiveBuff
            }

            return base.WhisperReceive(source, text);
        }

        public override DbItemTemplate GetItem(GamePlayer player, byte pageNumber, eMerchantWindowSlot slot)
        {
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
        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            base.ReceiveItem(source, item);
            BTPlayer player = source as BTPlayer;
            var playerQuests = GetItemQuestsApplicableForPlayer(player); 


            if (playerQuests.Any(a => a.Name == item.Name))
            {
                ClearChat(player);
                if (item.Quality < 97)
                {
                    SayTo(player, $"I'm sorry, but I need an item that is at least 97% quality!");
                    return false;
                }
                var craftedItem = allCraftedItems.FirstOrDefault(a => a.item.Name == item.Name);
               /* if (craftedItem == null)
                {
                    Console.WriteLine($"hasquest nah");
                    return false;
                }*/
                if (craftedItem.craftedItem.CraftingLevel <= 500)
                {
                    // Apply the ExtraCraftPoints ability effect
                    GiveBuff(player, (eCraftingSkill)craftedItem.craftedItem.CraftingSkillType);
                }

                // Convert the item to a unique item before adding to merchant stock
                DbItemUnique uniqueItem = new DbItemUnique(item.Template);
                uniqueItem.Quality = item.Quality;

                if (!string.IsNullOrEmpty(item.Creator) || item.IsCrafted)
                {
                    //create the new tags for the uniqueitem
                    DbItemData newItemData = new DbItemData
                    {
                        ObjectId = item.ObjectId,
                        CraftedBy = item.Creator,
                        AccountCraftedBy = item.ItemData != null ? item.ItemData.AccountCraftedBy : string.Empty,
                        IsCrafted = item.IsCrafted,
                        EnhancedBy = string.Empty
                    };
                    GameServer.Database.AddObject(newItemData);
                }

                
                
                // Save the unique item to the database
                GameServer.Database.AddObject(uniqueItem);

                // Add the unique item to merchant's stock
                if (AddItemToMerchantStock(uniqueItem, 1))
                {

                    SayTo(player, $"Thank you, {player.Name}! I have given you a small buff as a token of my appreciation!");
                    player.Inventory.RemoveItem(item);
                    return true;
                }
                else
                {
                    player.Out.SendMessage($"Something went wrong :(", eChatType.CT_Alliance, eChatLoc.CL_SystemWindow);
                }
            } else
            {
                ClearChat(player);
                SayTo(player, $"Hmm, I don't need that item");
                return false;
            }
            return false;
        }

        public ushort GetCraftingIcon(eCraftingSkill skill)
        {
            switch (skill)
            {
                case eCraftingSkill.ArmorCrafting:
                    return 498;
                case eCraftingSkill.WeaponCrafting:
                    return 499;
                case eCraftingSkill.Fletching:
                    return 489;
                case eCraftingSkill.SpellCrafting:
                    return 488;
                case eCraftingSkill.Tailoring:
                    return 492;
                case eCraftingSkill.Alchemy:
                    return 496;

            }
            return 10;
        }

        public void GiveBuff(BTPlayer player, eCraftingSkill skill)
        {
            // Cancel any existing effects on the player
            foreach (var f in player.EffectList)
            {
                f.Cancel(false);
            }

            // Use the new ability effect instead of the spell
            DOL.GS.SkillHandler.ExtraCraftPointsAbilityHandler.GrantExtraCraftPoints(
                player,
                skill,
                5, // Number of charges
                GetCraftingIcon(skill), // Icon ID
                3600 * 1000 // Duration in milliseconds (1 hour)
            );
        }

        /// <summary>
        /// Adds an item to the merchant's stock, either by incrementing existing stock or creating a new merchant item
        /// </summary>
        /// <param name="itemTemplateId">The item template ID to add</param>
        /// <param name="quantity">The quantity to add to stock</param>
        private bool AddItemToMerchantStock(DbItemTemplate itemTemplate, int quantity)
        {
            try
            {
                if (StockTradeItems == null)
                {
                    log.Error($"AddItemToMerchantStock Cannot add item to merchant stock - StockTradeItems is null for {this.Name}");
                    return false;
                }

                string dynamicListID = StockTradeItems.ItemsListID;
               
                /*if (!itemUnique.Id_nb.Contains("#"))
                {
                    log.Error($"AddItemToMerchantStock, trying to use an itemUnique without a # - {itemUnique.Id_nb}");
                    *return false;
                }*/
                 

                var existingMerchantItem = StockTradeItems.GetAllMerchantData().FirstOrDefault(a => a.DbItemTemplate.Name == itemTemplate.Name);
         
                if (existingMerchantItem != null)
                {
                    var newMerchantItem = new DbMerchantItem();
                    newMerchantItem.ItemListID = dynamicListID;
                    newMerchantItem.ItemTemplateID = itemTemplate.Id_nb;
                    newMerchantItem.PageNumber = existingMerchantItem.DbMerchantItem.PageNumber;
                    newMerchantItem.SlotPosition = existingMerchantItem.DbMerchantItem.SlotPosition;
                    newMerchantItem.StockCount = 1;

                    GameServer.Database.AddObject(newMerchantItem);

                    TradeItems.AddTradeItem(new MerchantRow()
                    {
                        DbItemTemplate = itemTemplate,
                        DbMerchantItem = newMerchantItem
                    });
                    log.Info($"AddItemToMerchantStock Created new merchant item record for {itemTemplate.Id_nb} with {quantity} stock at page {newMerchantItem.PageNumber}, slot {newMerchantItem.SlotPosition}");
                }
                else
                {
                    log.Error($"AddItemToMerchantStock Cant find a slot to put the new item on to.. {itemTemplate.Id_nb}");
                    return false;
                }
                CalculateLowestStockItems();
            }
            catch (Exception ex)
            {
                log.Error($"AddItemToMerchantStock Error adding item to merchant stock: {ex.Message}");
            }
            return true;
        }

        /// <summary>
        /// Finds the next available slot position in the merchant's inventory
        /// </summary>
        /// <param name="itemListID">The item list ID to search in</param>
        /// <returns>The next available slot position, or -1 if no slots are available</returns>
        private int FindNextAvailableSlot(string itemListID)
        {
            try
            {
                // Get all existing merchant items for this list
                var existingItems = GameServer.Database.SelectObjects<DbMerchantItem>(
                    DB.Column("ItemListID").IsEqualTo(itemListID)
                );

                // Create a set of used slot positions
                var usedSlots = new HashSet<int>();
                foreach (var item in existingItems)
                {
                    int slotPosition = item.PageNumber * MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS + item.SlotPosition;
                    usedSlots.Add(slotPosition);
                }

                // Find the first available slot (we'll limit to a reasonable number of slots)
                int maxSlots = MerchantTradeItems.MAX_PAGES_IN_TRADEWINDOWS * MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
                for (int i = 0; i < maxSlots; i++)
                {
                    if (!usedSlots.Contains(i))
                    {
                        return i;
                    }
                }

                return -1; // No available slots
            }
            catch (Exception ex)
            {
                log.Error($"Error finding next available slot: {ex.Message}");
                return -1;
            }
        }
        public bool HasItemInStock(DbItemTemplate item)
        {
            return StockTradeItems.IsInStock(item.Name);
        }

        /// <summary>
        /// Shows the dynamic merchant list to the player
        /// </summary>
        /// <param name="player">The player to show items to</param>
        private void ShowDynamicMerchantList(GamePlayer player)
        {
            try
            {
                if (StockTradeItems == null)
                {
                    player.Out.SendMessage("I don't have any items available right now.",
                        eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
                    return;
                }
                string cacheKey = $"dynamic_merchant_items_{InternalID}_{player.Level}";
                StockTrackingMerchantTradeItems tempTradeItems = player.TempProperties.GetProperty<StockTrackingMerchantTradeItems>(cacheKey);
                if (tempTradeItems == null || tempTradeItems.GetAllMerchantData().Count == 0)
                {

                    // Build new MerchantTradeItems for this player
                    tempTradeItems = new StockTrackingMerchantTradeItems($"temp_{player.Name}_{DateTime.Now.Ticks}");
                    tempTradeItems.ParentList = StockTradeItems;
                    // Get all items from the stock trade items
                    var allMerchantData = StockTradeItems.GetAllMerchantData();
                    int tempSlot = 0;
                    int added = 0;
                    //Console.WriteLine($"Got {allMerchantData.Count} merchantitems");
                    // Add items to the temporary trade items list
                    List<string> addedItemIDs = new List<string>();
                    foreach (var merchantItemGrp in allMerchantData.OrderBy(a => a.DbItemTemplate.Object_Type).ThenBy(a => a.DbItemTemplate.Level).ThenBy(a => a.DbItemTemplate.Item_Type).GroupBy(a => new { page = a.DbMerchantItem.PageNumber, slot = a.DbMerchantItem.SlotPosition }))
                    {
                        MerchantRow merchantItem = merchantItemGrp.FirstOrDefault(a => a.DbMerchantItem.StockCount > 0);
                        if (merchantItem == null)
                        {
                            merchantItem = merchantItemGrp.FirstOrDefault();
                        }
                        bool isItemValid = false;

                        // Check if item is in stock
                        if (!StockTradeItems.IsInStock(merchantItem.DbItemTemplate.Name))
                        {
                            //continue; // Skip out of stock items
                        }

                        // check if item is in player's level range
                        
                        if (merchantItem.DbItemTemplate.Level > Level)
                            continue;
                        

                        // Apply custom filters for armor and weapon types
                        DbItemTemplate item = merchantItem.DbItemTemplate;
                        
                        if (GlobalConstants.IsArmor(item.Object_Type))
                        {
                            eObjectType playerArmorType = LootGeneratorUniqueItem.GetArmorType(player.Realm, (eCharacterClass)player.CharacterClass.ID, player.Level);
                            if (playerArmorType != (eObjectType)item.Object_Type)
                            {
                                continue;
                            }
                        }
                        else if (GlobalConstants.IsWeapon(item.Object_Type))
                        {
                            List<eObjectType> weaponTypes = new();
                            switch (player.Realm)
                            {
                                case eRealm.Albion:
                                    weaponTypes = GeneratedUniqueItem.GetAlbionWeaponTypes((eCharacterClass)player.CharacterClass.ID);
                                    break;
                                case eRealm.Midgard:
                                    weaponTypes = GeneratedUniqueItem.GetMidgardWeaponTypes((eCharacterClass)player.CharacterClass.ID);
                                    break;
                                case eRealm.Hibernia:
                                    weaponTypes = GeneratedUniqueItem.GetHiberniaWeaponTypes((eCharacterClass)player.CharacterClass.ID);
                                    break;
                            }
                            if (!weaponTypes.Contains((eObjectType)item.Object_Type))
                            {
                                continue;
                            }
                        }
                        
                        // Apply wearable filter if needed
                        if (!GameServer.ServerRules.CheckAbilityToUseItem(player, item))
                        {
                            continue; // Skip items the player can't wear
                        }

                        // Calculate page and slot from tempSlot position
                        int page = tempSlot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
                        int slot = tempSlot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;


                        // Add to temporary trade items
                        tempTradeItems.AddTradeItem(new MerchantRow()
                        {
                            DbItemTemplate = merchantItem.DbItemTemplate,
                            DbMerchantItem = new DbMerchantItem()
                            {
                                PageNumber = page,
                                SlotPosition = slot,
                                StockCount = merchantItem.DbMerchantItem.StockCount,
                                AllowAdd = false
                            }
                        });
                        addedItemIDs.Add(merchantItem.DbItemTemplate.Id_nb);
                        added++;
                        tempSlot++;
                    }
                    if (added < 50)
                    {
                        foreach (var merchantItemGrp in allMerchantData.OrderBy(a => a.DbItemTemplate.Object_Type).ThenBy(a => a.DbItemTemplate.Level).ThenBy(a => a.DbItemTemplate.Item_Type).GroupBy(a => new { page = a.DbMerchantItem.PageNumber, slot = a.DbMerchantItem.SlotPosition }))
                        {
                            MerchantRow merchantItem = merchantItemGrp.FirstOrDefault(a => a.DbMerchantItem.StockCount > 0);
                            if (merchantItem == null)
                            {
                                merchantItem = merchantItemGrp.FirstOrDefault();
                            }
                            // Calculate page and slot from tempSlot position
                            int page = tempSlot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
                            int slot = tempSlot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;


                            // Add to temporary trade items
                            tempTradeItems.AddTradeItem(new MerchantRow()
                            {
                                DbItemTemplate = merchantItem.DbItemTemplate,
                                DbMerchantItem = new DbMerchantItem()
                                {
                                    PageNumber = page,
                                    SlotPosition = slot,
                                    StockCount = merchantItem.DbMerchantItem.StockCount,
                                    AllowAdd = false
                                }
                            });
                            addedItemIDs.Add(merchantItem.DbItemTemplate.Id_nb);
                            added++;
                            tempSlot++;
                            if (added > 100) break;
                        }
                    }

                    if (added > 0)
                    {
                        player.TempProperties.SetProperty(cacheKey, tempTradeItems);
                    }
                }
                
                // Store the temporary trade items and original items in player's temp properties
                player.TempProperties.SetProperty("dynamic_merchant_items", tempTradeItems);
                player.TempProperties.SetProperty("dynamic_merchant_original_items", StockTradeItems);
                player.TempProperties.SetProperty("sending_dynamic_trade_items_merchant", true);
                // Send the merchant window with the temporary trade items
                player.Out.SendMerchantWindow(tempTradeItems, eMerchantWindowType.Normal);
                player.TempProperties.SetProperty("sending_dynamic_trade_items_merchant", false);

                // Send a message to the player
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language,
                    "GameMerchant.GetExamineMessages.BuyItemsFor", this.Name, "gold"),
                    eChatType.CT_Say, eChatLoc.CL_ChatWindow);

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
                log.Info($"TownSupplyMerchant Buy");
                bool inBuybackMode = player.TempProperties.GetProperty<string>(BUYBACK_MODE_PROPERTY, "") == InternalID;
                if (inBuybackMode)
                {
                    OnPlayerBuyback(player, item_slot, number);
                    return;
                }

                // Get the item template from temp properties first
                int pagenumber = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
                int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
                
                var tempTradeItems = player.TempProperties.GetProperty<MerchantTradeItems>("dynamic_merchant_items");
                var originalTradeItems = player.TempProperties.GetProperty<StockTrackingMerchantTradeItems>("dynamic_merchant_original_items");
                
                if (tempTradeItems == null || originalTradeItems == null)
                {
                    player.Out.SendMessage("No items are currently available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    if (tempTradeItems == null)
                    {
                        log.Error($"tempTradeItems null");
                    }
                    if (originalTradeItems == null)
                    {
                        log.Error($"originalTradeItems null");
                    }

                    return;
                }

                // Get the item template from temporary trade items
                DbItemTemplate template = tempTradeItems.GetItem(pagenumber, (eMerchantWindowSlot)slotnumber);
                if (template == null)
                {
                    player.Out.SendMessage("The selected item is no longer available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Single out-of-stock check to prevent dialog box
                if (!originalTradeItems.IsInStock(template.Name))
                {
                    player.Out.SendMessage("This item is currently out of stock.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Find the original page and slot for this item
                int originalPage = -1;
                int originalSlot = -1;

                var allMerchantData = this.TradeItems.GetAllMerchantData();

                foreach (var merchantItem in allMerchantData)
                {
                    //when back ,add itemunique support to this
                    //template could be an itemunique at this point
                    if (merchantItem.DbItemTemplate.Id_nb == template.Id_nb)
                    {
                        originalPage = merchantItem.DbMerchantItem.PageNumber;
                        originalSlot = merchantItem.DbMerchantItem.SlotPosition;
                        break;
                    }
                }

                if (originalPage == -1 || originalSlot == -1)
                {
                    player.Out.SendMessage("The selected item is no longer available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                
                Stopwatch finalStageWatch = Stopwatch.StartNew();
                // Process the purchase (use base merchant logic)
                BTUtils.MeasurePerformance(() => ProcessItemPurchase(player, template, number));

                // Decrement stock count using original page and slot
                BTUtils.MeasurePerformance(() => originalTradeItems.DecrementStock(originalPage, originalSlot, template.Id_nb));

                // Refresh the merchant window
                BTUtils.MeasurePerformance(() => ShowDynamicMerchantList(player));
                BTUtils.MeasurePerformance(() => CalculateLowestStockItems());

                finalStageWatch.Stop();
                log.Info($"[PERFORMANCE] finalStageWatch took {finalStageWatch.ElapsedMilliseconds}ms");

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

                Stopwatch watch3 = Stopwatch.StartNew();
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
                watch3.Stop();
                log.Info($"[PERFORMANCE] ProcessItemPurchase(main) took {watch3.ElapsedMilliseconds}ms");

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


                BTPlayer btPlayer = player as BTPlayer;
                Stopwatch watch = Stopwatch.StartNew();
                btPlayer.OnDoAction(EPlayerAction.BuyItemFromMerchant, new BuyItemFromMerchantEventArgs(item));
                watch.Stop();
                log.Info($"[PERFORMANCE] OnDoAction(BuyFromMerchant) took {watch.ElapsedMilliseconds}ms");
                // Log the transaction

                Stopwatch watch2 = Stopwatch.StartNew();
                InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, template, amountToBuy);
                InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, totalValue);
                watch2.Stop();
                log.Info($"[PERFORMANCE] LogInventory took {watch2.ElapsedMilliseconds}ms");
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

            if (StockTradeItems != null)
            {
                var allItems = StockTradeItems.GetAllItems();
                var stockCounts = StockTradeItems.GetAllStockCounts();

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

            return list;
        }
    }
}
