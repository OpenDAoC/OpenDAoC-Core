 
using System;
using System.Reflection;
using log4net;
using DOL.Database;
using DOL.Events;
using DOL.GS.ServerProperties;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.RealmAbilities;
using System.Dynamic;
using DOL.GS.SalvageCalc;
using DOL.GS.PacketHandler;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Primitives;
using System.IO;
using Blackthorn.GS;
using System.Diagnostics;

namespace DOL.GS.GameEvents
{
    public static class UpdateItemPrices
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public static void StartScript(List<DbItemTemplate> allItems)
        {
            //return;

            log.Info("running UpdateItemPrices script");
            if (!ServerProperties.Properties.ENABLE_ITEM_PRICE_UPDATE_SCRIPT)
            {
                return;
            }
             

            // Get all crafted items from database to check if items are craftable
            var allLootTemplates = GameServer.Database.SelectAllObjects<DbLootTemplate>().ToList();
            var allCraftedItems = GameServer.Database.SelectAllObjects<DbCraftedItem>().ToList();
            var allCraftedItemIngredients = GameServer.Database.SelectAllObjects<DbCraftedXItem>().ToList();
            // var craftedItemIds = new HashSet<string>(allCraftedItems.Select(c => c.Id_nb.ToLower()));
            // var craftedItems = allCraftedItems.ToDictionary(a => a.Id_nb.ToLower(), a => a);
            var craftedItems = new Dictionary<string, DbCraftedItem>();
            foreach (var item in allCraftedItems)
            {
                if (!craftedItems.ContainsKey(item.Id_nb.ToLower()))
                {
                    craftedItems.Add(item.Id_nb.ToLower(), item);
                }
            }
            // Get all craft ingredients for calculating craft costs
            var allCraftedXItems = GameServer.Database.SelectAllObjects<DbCraftedXItem>().ToList();

            List<string> packageIdIgnoreList = new List<string>()
            {
                "darknessfallsmerchants",
                "trashloot"
            };
            // Create a dictionary for fast lookup of ingredients by crafted item ID
            var ingredientLookup = allCraftedXItems
                .GroupBy(x => x.CraftedItemId_nb.ToLower())
                .ToDictionary(g => g.Key, g => g.ToList());
             
            var salvageCalculator = new SalvageCalculator();
            int updatedCount = 0;
            
            log.Info($"Processinggg {allItems.Count} items...");
            foreach (var template in allLootTemplates)
            {
                template.ItemTemplateID = template.ItemTemplateID.ToLower();
            }
            foreach (var ing in allCraftedItemIngredients)
            {
                ing.IngredientId_nb = ing.IngredientId_nb.ToLower();
            }
            var itemLookup = allItems.ToDictionary(i => i.Id_nb.ToLower(), i => i);
            int attempts = 0;
            bool enableDebug = false;
            foreach (var item in allItems)//.Take(10030))
            {
                //if (item.Level < 48) continue;
                //if (item.Object_Type != (int)eObjectType.Sword) continue;
                // if (!item.Name.Contains("villa")) continue;

                bool typeValid = false;
                if (GlobalConstants.IsArmor(item.Object_Type) || GlobalConstants.IsWeapon(item.Object_Type) || item.Object_Type == (int)eObjectType.Magical)
                {
                    typeValid = true;
                }
                if (!typeValid) continue;

                if (packageIdIgnoreList.Contains(item.PackageID)) continue;

                string idNb = item.Id_nb.ToLower();
                DbCraftedXItem material = null;
                foreach (var craftMaterial in allCraftedItemIngredients)
                {
                    if (craftMaterial.IngredientId_nb == idNb)
                    {
                        material = craftMaterial;
                        break;
                    }
                }
                if (material != null)
                {
                    log.Info($"Skip material {item.Name}");
                    continue;
                }
                bool dropsFromMobs = false;
                foreach (var template in allLootTemplates)
                {
                    if (template.ItemTemplateID == idNb)
                    {
                        dropsFromMobs = true;
                    }
                }
                //If it doesn't drop from a mob, and isnt a crafted item, skip.
                if (!dropsFromMobs && !craftedItems.ContainsKey(idNb))
                {
                    if (enableDebug)
                    {
                      //  log.Info($"MERCHANT ONLY? {item.Name}");
                    }
                   // continue;
                }
                attempts += 1;
                //if (attempts > 300) break;

                using (PerformanceMeasurer measure = new PerformanceMeasurer($"itemprice_{item.Id_nb}", 5))
                {
                    try
                    {
                        long newPrice = 0;

                        // Check if item is craftable
                        string priceCalcType = $"default";
                        if (craftedItems.ContainsKey(idNb))
                        {
                            measure.Start($"Craft");
                            // Item is craftable - calculate price based on craft ingredients
                            newPrice = CalculateCraftPrice(item, craftedItems[idNb], ingredientLookup, allItems, itemLookup);
                            measure.Start($"End");
                            priceCalcType = "craft";
                        }
                        else
                        {
                            measure.Start($"Salvage");
                            // Item is not craftable - calculate price based on salvage materials
                            newPrice = CalculateSalvagePrice(item, salvageCalculator, allItems);
                            measure.End($"Salvage");
                            if (newPrice == -1)
                            {
                                log.Info($"-1 error for {item.Name}");
                                break;
                            }
                            if (newPrice > 0)
                            {
                                priceCalcType = "salvage";
                            }
                        }
                        if (newPrice < 0) newPrice = 0;

                        if (priceCalcType == "default")
                        {
                            if (GlobalConstants.IsArmor(item.Object_Type) || GlobalConstants.IsWeapon(item.Object_Type))
                            {
                                log.Info($"No price calc for {item.Name} ({item.Id_nb})");
                            }
                            continue;
                        }

                        if (newPrice == 0)
                        {
                            //log.Info($"Price0 Setting {item.Name} to price 0");
                        }
                        if (enableDebug)
                        {
                            //log.Info($"Updated {item.Name} via {priceCalcType} calc from {Money.GetShortString(item.Price)} to {Money.GetShortString(newPrice)} ({item.Id_nb}, realm {item.Realm}, level {item.Level})");
                        }
                        // Update the item price if it's different
                        if (item.Price != newPrice)
                        {
                            if (enableDebug)
                            {
                                log.Info($"Updated {item.Name} via {priceCalcType} calc from {Money.GetShortString(item.Price)} to {Money.GetShortString(newPrice)} ({item.Id_nb}, realm {item.Realm}, level {item.Level})");
                            }
                            item.Dirty = true;
                            item.AllowUpdate = true;
                            item.Price = newPrice;
                            GameServer.Database.SaveObject(item);
                            updatedCount++;

                            if (updatedCount % 100 == 0)
                            {
                                log.Info($"Updated {updatedCount} items price's so far...");
                                log.Info($"Updated {updatedCount} items price's so far...");
                                log.Info($"Updated {updatedCount} items price's so far...");
                            }
                        }
                        if (newPrice < item.Price / 2)
                        {
                            //log.Info($"largegap Updated {item.Name} via {priceCalcType} calc from {Money.GetShortString(item.Price)} to {Money.GetShortString(newPrice)} ({item.Id_nb}, realm {item.Realm}, level {item.Level})");
                        }
                    }
                    catch (Exception ex)
                    {
                        log.Error($"Error processing item {item.Id_nb}: {ex.Message}");
                    }
                }
            }
            
            log.Info($"UpdateItemPrices script completed. Updated {updatedCount} items.");
        }
        
        private static long CalculateCraftPrice(DbItemTemplate item, DbCraftedItem recipe, Dictionary<string, List<DbCraftedXItem>> ingredientLookup, List<DbItemTemplate> allItems, Dictionary<string, DbItemTemplate> itemLookup)
        {
            var secondaryCraftingSkills = new List<eCraftingSkill>() {
                    eCraftingSkill.MetalWorking, eCraftingSkill.LeatherCrafting, eCraftingSkill.ClothWorking, eCraftingSkill.WoodWorking
                };
            if (!ingredientLookup.TryGetValue(item.Id_nb.ToLower(), out var ingredients))
            {
                log.Warn($"No ingredients found for craftable item {item.Id_nb}");
                return item.Price; // Keep existing price if no ingredients found
            }
            
            long totalCost = 0;
            
            foreach (var ingredient in ingredients)
            {
                if (itemLookup.TryGetValue(ingredient.IngredientId_nb.ToLower(), out var ingredientItem))
                {
                   
                    totalCost += ingredientItem.Price * ingredient.Count;
                    //totalCost += GetItemSellPriceFromPrice(ingredientItem.Price) * ingredient.Count;
                }
                else
                {
                    log.Warn($"Ingredient item {ingredient.IngredientId_nb} not found for {item.Id_nb}");
                }
            }

            //totalCost is now the sum of every ingredient's Price

            long pricetoset = 0;

            //we need to get 62.3 from merchant
            //item price needs to be 124.3
          //  double weirdMult = 1 / (((double)Properties.CRAFTING_SELLBACK_PERCENT / 100) * ((double)Properties.ITEM_SELL_RATIO / 100));

            //log.Info($"{item.Name} craft ingredient cost is {totalCost}");
            if (secondaryCraftingSkills.Contains((eCraftingSkill)recipe.CraftingSkillType))
                pricetoset = (long)(totalCost * (double)Properties.CRAFTING_SECONDARYCRAFT_SELLBACK_PERCENT / 100) * (100 / Properties.ITEM_SELL_RATIO);
            else
                pricetoset = (long)(totalCost * (double)Properties.CRAFTING_SELLBACK_PERCENT / 100) * (100 / Properties.ITEM_SELL_RATIO);

            return pricetoset;
        }
        
        private static long CalculateSalvagePrice(DbItemTemplate item, SalvageCalculator salvageCalculator, List<DbItemTemplate> allItems)
        {
            try
            {
                // Create a temporary inventory item to use with the salvage calculator
                /*var tempItem = new DbInventoryItem
                {
                    ITemplate_Id = item.Id_nb,
                    Count = 1,
                    Condition = item.MaxCondition,
                    Durability = item.MaxDurability,
                    Quality = item.Quality
                };*/

                Stopwatch watch = Stopwatch.StartNew();
                var tempItem = new GameInventoryItem(item);
                
                // Get salvage return which includes the recommended price (MSRP)
                var salvageReturn = salvageCalculator.GetSalvage(null, tempItem, true);
                watch.Stop();
                if (string.IsNullOrEmpty(salvageReturn.ID))
                {
                    log.Error($"no salvage returns for {item.Name}, took {watch.ElapsedMilliseconds}ms");
                    return -10;
                }
                DbItemTemplate salvageMatItem = allItems.FirstOrDefault(a => a.Id_nb == salvageReturn.ID);
                if (salvageMatItem == null)
                {
                    log.Error($"Can not find item {salvageReturn.ID} for salvage price calc for item {item.Name}");
                    return -1;
                }
                if (item.Name.Contains("Pattern"))
                {
                    log.Info($"{item.Name} salvages into {salvageReturn.ID}");
                }
                //long totalSalvageSellPrice = GetItemSellPriceToMerchant(salvageMatItem) * salvageReturn.Count;
                long totalSalvageSellPrice = salvageMatItem.Price * salvageReturn.Count;
              //  log.Info($"SALVAGE {item.Name}, totalSalvagePrice (to buy):{Money.GetShortString(totalSalvageSellPrice)}, salvageMatItem: {salvageMatItem.Name}.. x{salvageReturn.Count}");

                return (long)(totalSalvageSellPrice * (double)Properties.CRAFTING_SALVAGE_SELLBACK_PERCENT / 100);
               // return (long)(totalSalvageSellPrice * (double)Properties.CRAFTING_SALVAGE_SELLBACK_PERCENT / 100) * (100 / Properties.ITEM_SELL_RATIO);
                //  return (long)(totalSalvageSellPrice * Properties.ITEM_SELL_RATIO / 100);
            }
            catch (Exception ex)
            {
                log.Error($"Error calculating salvage price for {item.Id_nb}: {ex.Message}");
                return -1;
            }
        }

        public static long GetItemSellPriceToMerchant(DbItemTemplate item)
        {
            int itemCount = 1;
            int packSize = Math.Max(1, item.PackSize);

            long val = (long)(item.Price * itemCount / packSize * (double)(ServerProperties.Properties.ITEM_SELL_RATIO / 100));

            if (item.Price == 1 && val == 0)
                val = item.Price * itemCount / packSize;

            if (!item.IsDropable)
            {
                val = 0;
            }
            return val;
        }
        public static long GetItemSellPriceFromPrice(long price)
        {
            int itemCount = 1;
            int packSize = 1;

            long val = (long)(price * itemCount / packSize * (double)(ServerProperties.Properties.ITEM_SELL_RATIO / 100));

            if (price == 1 && val == 0)
                val = price * itemCount / packSize;

     
            return val;
        }

    }
}
