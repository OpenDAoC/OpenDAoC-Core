using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Keeps;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&craftmacro",
        ePrivLevel.Player,
        "Crafting macros and utilities",
        "'/craftmacro set <#>' to set how many items you want to craft",
        "'/craftmacro clear' to reset to crafting once",
        "'/craftmacro show' to show the current craft settings",
        "'/craftmacro buy' to buy the necessary materials to craft one item",
        "'/craftmacro buy <#>' to buy the necessary materials to craft <#> items",
        "'/craftmacro buyto <#>' to buy only the missing materials to craft <#> items")]
    public class CraftMacroCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length >= 2)
            {
                #region set

                if (args[1] == "set")
                {
                    if (args.Length >= 3)
                    {
                        int.TryParse(args[2], out int count);
                        if (count == 0)
                        {
                            DisplayMessage(client, "Use: /craft set <#>");
                            return;
                        }

                        if (count > 100)
                        {
                            count = 100;
                        }

                        client.Player.TempProperties.SetProperty(CraftAction.CRAFT_QUEUE_LENGTH_PROPERTY, count);
                        DisplayMessage(client, $"Crafting queue set to {count} items");
                    }
                    else
                    {
                        DisplayMessage(client, "Use: /craft set <#>");
                    }
                }

                #endregion

                #region clear

                if (args[1] == "clear")
                {

                    client.Player.TempProperties.RemoveProperty(CraftAction.CRAFT_QUEUE_LENGTH_PROPERTY);

                    var recipe = client.Player.TempProperties.GetProperty<Recipe>(CraftAction.RECIPE_TO_CRAFT_PROPERTY);
                    if (recipe != null)
                    {
                        client.Player.TempProperties.RemoveProperty(CraftAction.RECIPE_TO_CRAFT_PROPERTY);
                    }

                    DisplayMessage(client, "Crafting queue reset to 1 and item cleared");
                }

                #endregion

                #region show

                if (args[1] == "show")
                {
                    if (client.Player.TempProperties.GetProperty<int>(CraftAction.CRAFT_QUEUE_LENGTH_PROPERTY) != 0)
                        DisplayMessage(client,
                            $"Crafting queue set to {client.Player.TempProperties.GetProperty<int>(CraftAction.CRAFT_QUEUE_LENGTH_PROPERTY)}");
                    else
                        DisplayMessage(client, "Crafting queue set to 1");
                }

                #endregion

                #region buy
                if (args[1] == "buy")
                {
                    int amount = 1;
                    if (args.Length >= 3)
                    {
                        int.TryParse(args[2], out amount);
                        if (amount == 0)
                        {
                            amount = 1;
                        }
                    }

                    var recipe = client.Player.TempProperties.GetProperty<Recipe>(CraftAction.RECIPE_TO_CRAFT_PROPERTY);
                    if (recipe != null)
                    {
                        // Search for merchants within the player's radius
                        ushort radius = 500; // Set the desired radius for searching
                        var npcsInRadius = client.Player.GetNPCsInRadius(radius);

                        IList<Ingredient> recipeIngredients;

                        lock (recipe.Lock)
                        {
                            recipeIngredients = recipe.Ingredients;
                        }

                        // Loop through each NPC in the radius
                        foreach (var npc in npcsInRadius)
                        {
                            if (npc is GameMerchant merchant)
                            {
                                // Check if TradeItems is null
                                if (merchant.TradeItems == null)
                                {
                                    Console.WriteLine(merchant.Name+" Merchant has no trade items available.");
                                    continue; // Skip this merchant if no trade items
                                }

                                var merchantitems = DOLDB<DbMerchantItem>.SelectObjects(DB.Column("ItemListID")
                                    .IsEqualTo(merchant.TradeItems.ItemsListID));

                                foreach (var ingredient in recipeIngredients)
                                {
                                    bool bought = false;
                                    foreach (var items in merchantitems)
                                    {
                                        if (bought) continue;
                                        var item =
                                            GameServer.Database.FindObjectByKey<DbItemTemplate>(items.ItemTemplateID);
                                        if (item.Id_nb == "beetle_carapace") continue; // Exclude beetle carapace
                                        if (item != ingredient.Material) continue;
                                        merchant.OnPlayerBuy(client.Player, items.SlotPosition, items.PageNumber,
                                            ingredient.Count * amount);
                                        bought = true;
                                    }
                                }
                            }
                            else if (npc is GameGuardMerchant guardMerchant)
                            {
                                // Check if TradeItems is null
                                if (guardMerchant.TradeItems == null)
                                {
                                    Console.WriteLine(guardMerchant.Name + "Guard Merchant has no trade items available.");
                                    continue; // Skip this merchant if no trade items
                                }

                                var merchantitems = DOLDB<DbMerchantItem>.SelectObjects(DB.Column("ItemListID")
                                    .IsEqualTo(guardMerchant.TradeItems.ItemsListID));

                                foreach (var ingredient in recipeIngredients)
                                {
                                    bool bought = false;
                                    foreach (var items in merchantitems)
                                    {
                                        if (bought) continue;
                                        var item =
                                            GameServer.Database.FindObjectByKey<DbItemTemplate>(items.ItemTemplateID);
                                        if (item.Id_nb == "beetle_carapace") continue;
                                        if (item != ingredient.Material) continue;
                                        guardMerchant.OnPlayerBuy(client.Player, items.SlotPosition, items.PageNumber,
                                            ingredient.Count * amount);
                                        bought = true;
                                    }
                                }
                            }
                            else if (npc is GuardCurrencyMerchant guardCurrencyMerchant)
                            {
                                // Check if TradeItems is null
                                if (guardCurrencyMerchant.TradeItems == null)
                                {
                                    Console.WriteLine(guardCurrencyMerchant.Name + "Guard Currency Merchant has no trade items available.");
                                    continue; // Skip this merchant if no trade items
                                }

                                var merchantitems = DOLDB<DbMerchantItem>.SelectObjects(DB.Column("ItemListID")
                                    .IsEqualTo(guardCurrencyMerchant.TradeItems.ItemsListID));

                                foreach (var ingredient in recipeIngredients)
                                {
                                    bool bought = false;
                                    foreach (var items in merchantitems)
                                    {
                                        if (bought) continue;
                                        var item =
                                            GameServer.Database.FindObjectByKey<DbItemTemplate>(items.ItemTemplateID);
                                        if (item.Id_nb == "beetle_carapace") continue;
                                        if (item != ingredient.Material) continue;
                                        guardCurrencyMerchant.OnPlayerBuy(client.Player, items.SlotPosition, items.PageNumber,
                                            ingredient.Count * amount);
                                        bought = true;
                                    }
                                }
                            }
                        }

                        // If no merchants with the required materials were found in the radius
                        DisplayMessage(client, "No merchants with the required ingredients found in the radius.");
                        return;
                    }

                    DisplayMessage(client, "No recipe selected, start crafting an item first");
                }


                #endregion

                #region buyto

                if (args[1] == "buyto")
                {
                    if (args.Length < 3)
                    {
                        DisplayMessage(client, "Use: /craft buyto <#>");
                        return;
                    }

                    if (int.TryParse(args[2], out int amount))
                    {
                        if (amount == 0)
                        {
                            amount = 1;
                        }
                    }
                    else
                    {
                        DisplayMessage(client, "Use: /craft buyto <#>");
                        return;
                    }

                    var recipe = client.Player.TempProperties.GetProperty<Recipe>(CraftAction.RECIPE_TO_CRAFT_PROPERTY);
                    if (recipe != null)
                    {
                        if (client.Player.TargetObject is GameMerchant merchant)
                        {
                            var merchantitems = DOLDB<DbMerchantItem>.SelectObjects(DB.Column("ItemListID")
                                .IsEqualTo(merchant.TradeItems.ItemsListID));

                            IList<Ingredient> recipeIngredients;

                            lock (recipe.Lock)
                            {
                                recipeIngredients = recipe.Ingredients;
                            }

                            var playerItems = new List<DbInventoryItem>(); 

                            lock (client.Player.Inventory.Lock)
                            {
                                foreach (var pItem in client.Player.Inventory.AllItems)
                                {
                                    if (pItem.SlotPosition < (int)eInventorySlot.FirstBackpack ||
                                        pItem.SlotPosition > (int)eInventorySlot.LastBackpack)
                                        continue; 
                                    playerItems.Add(pItem);
                                }
                            }

                            foreach (var ingredient in recipeIngredients)
                            {
                                bool bought = false;
                                foreach (var items in merchantitems)
                                {
                                    if(bought) continue;
                                    var item =
                                        GameServer.Database.FindObjectByKey<DbItemTemplate>(items.ItemTemplateID);
                                    if (item.Id_nb == "beetle_carapace") continue;
                                    if (item != ingredient.Material) continue;
                                    int playerAmount = 0;

                                    foreach (var pItem in playerItems)
                                    {
                                        if (pItem.Template == ingredient.Material)
                                            playerAmount += pItem.Count;
                                    }

                                    merchant.OnPlayerBuy(client.Player, items.SlotPosition, items.PageNumber,
                                        (ingredient.Count * amount) - playerAmount);
                                    bought = true;
                                }
                            }

                            DisplayMessage(client, $"Bought items to craft {amount}x {recipe.Product.Name}");
                            return;
                        }

                        DisplayMessage(client, "You must target a merchant");
                        return;
                    }

                    DisplayMessage(client, "No recipe selected, start crafting an item first");
                }

                #endregion
            }
            else
            {
                DisplaySyntax(client);
            }
        }
    }
}
