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

                        var purchasedIngredients = new HashSet<string>();

                        // Loop through each NPC in the radius
                        foreach (var npc in npcsInRadius)
                        {
                            if (npc is GameMerchant merchant && merchant.TradeItems != null)
                            {
                                var merchantitems = DOLDB<DbMerchantItem>.SelectObjects(
                                    DB.Column("ItemListID").IsEqualTo(merchant.TradeItems.ItemsListID));

                                foreach (var ingredient in recipeIngredients)
                                {
                                    // Skip if already purchased
                                    if (purchasedIngredients.Contains(ingredient.Material.Id_nb))
                                        continue;

                                    foreach (var items in merchantitems)
                                    {
                                        var item = GameServer.Database.FindObjectByKey<DbItemTemplate>(items.ItemTemplateID);
                                        if (item == null || item.Id_nb == "beetle_carapace") continue;

                                        if (item == ingredient.Material)
                                        {
                                            merchant.OnPlayerBuy(client.Player, items.SlotPosition, items.PageNumber,
                                                ingredient.Count * amount);

                                            // Mark ingredient as bought so no other merchant sells it again
                                            purchasedIngredients.Add(ingredient.Material.Id_nb);
                                            break;
                                        }
                                    }
                                }
                            }

                            else if (npc is GameGuardMerchant guardMerchant && guardMerchant.TradeItems != null)
                            {
                                var merchantitems = DOLDB<DbMerchantItem>.SelectObjects(
                                    DB.Column("ItemListID").IsEqualTo(guardMerchant.TradeItems.ItemsListID));

                                foreach (var ingredient in recipeIngredients)
                                {
                                    if (purchasedIngredients.Contains(ingredient.Material.Id_nb))
                                        continue;

                                    foreach (var items in merchantitems)
                                    {
                                        var item = GameServer.Database.FindObjectByKey<DbItemTemplate>(items.ItemTemplateID);
                                        if (item == null || item.Id_nb == "beetle_carapace") continue;

                                        if (item == ingredient.Material)
                                        {
                                            guardMerchant.OnPlayerBuy(client.Player, items.SlotPosition, items.PageNumber,
                                                ingredient.Count * amount);

                                            purchasedIngredients.Add(ingredient.Material.Id_nb);
                                            break;
                                        }
                                    }
                                }
                            }
                            else if (npc is GuardCurrencyMerchant guardCurrencyMerchant && guardCurrencyMerchant.TradeItems != null)
                            {
                                var merchantitems = DOLDB<DbMerchantItem>.SelectObjects(
                                    DB.Column("ItemListID").IsEqualTo(guardCurrencyMerchant.TradeItems.ItemsListID));

                                foreach (var ingredient in recipeIngredients)
                                {
                                    if (purchasedIngredients.Contains(ingredient.Material.Id_nb))
                                        continue;

                                    foreach (var items in merchantitems)
                                    {
                                        var item = GameServer.Database.FindObjectByKey<DbItemTemplate>(items.ItemTemplateID);
                                        if (item == null || item.Id_nb == "beetle_carapace") continue;

                                        if (item == ingredient.Material)
                                        {
                                            guardCurrencyMerchant.OnPlayerBuy(client.Player, items.SlotPosition, items.PageNumber,
                                                ingredient.Count * amount);

                                            purchasedIngredients.Add(ingredient.Material.Id_nb);
                                            break;
                                        }
                                    }
                                }
                            }
                        }
                    }
                    else
                    {
                        DisplayMessage(client, "No recipe selected, start crafting an item first");
                    }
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

                    if (!int.TryParse(args[2], out int amount) || amount <= 0)
                    {
                        amount = 1;
                    }

                    var recipe = client.Player.TempProperties.GetProperty<Recipe>(CraftAction.RECIPE_TO_CRAFT_PROPERTY);
                    if (recipe != null)
                    {
                        ushort radius = 500; // same as buy
                        var npcsInRadius = client.Player.GetNPCsInRadius(radius);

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

                        // prevent duplicate buys across merchants
                        var purchasedIngredients = new HashSet<string>();

                        foreach (var npc in npcsInRadius)
                        {
                            if (npc is GameMerchant merchant && merchant.TradeItems != null)
                            {
                                var merchantitems = DOLDB<DbMerchantItem>.SelectObjects(
                                    DB.Column("ItemListID").IsEqualTo(merchant.TradeItems.ItemsListID));

                                foreach (var ingredient in recipeIngredients)
                                {
                                    if (purchasedIngredients.Contains(ingredient.Material.Id_nb))
                                        continue;

                                    foreach (var items in merchantitems)
                                    {
                                        var item = GameServer.Database.FindObjectByKey<DbItemTemplate>(items.ItemTemplateID);
                                        if (item == null || item.Id_nb == "beetle_carapace") continue;
                                        if (item != ingredient.Material) continue;

                                        int playerAmount = 0;
                                        foreach (var pItem in playerItems)
                                        {
                                            if (pItem.Template == ingredient.Material)
                                                playerAmount += pItem.Count;
                                        }

                                        int missing = (ingredient.Count * amount) - playerAmount;
                                        if (missing > 0)
                                        {
                                            merchant.OnPlayerBuyUnits(player: client.Player, item_slot: items.SlotPosition, pagenumber: items.PageNumber, count: missing);
                                            purchasedIngredients.Add(ingredient.Material.Id_nb);
                                        }
                                        break;
                                    }
                                }
                            }
                            else if (npc is GameGuardMerchant guardMerchant && guardMerchant.TradeItems != null)
                            {
                                var merchantitems = DOLDB<DbMerchantItem>.SelectObjects(
                                    DB.Column("ItemListID").IsEqualTo(guardMerchant.TradeItems.ItemsListID));

                                foreach (var ingredient in recipeIngredients)
                                {
                                    if (purchasedIngredients.Contains(ingredient.Material.Id_nb))
                                        continue;

                                    foreach (var items in merchantitems)
                                    {
                                        var item = GameServer.Database.FindObjectByKey<DbItemTemplate>(items.ItemTemplateID);
                                        if (item == null || item.Id_nb == "beetle_carapace") continue;
                                        if (item != ingredient.Material) continue;

                                        int playerAmount = 0;
                                        foreach (var pItem in playerItems)
                                        {
                                            if (pItem.Template == ingredient.Material)
                                                playerAmount += pItem.Count;
                                        }

                                        int missing = (ingredient.Count * amount) - playerAmount;
                                        if (missing > 0)
                                        {
                                            guardMerchant.OnPlayerBuyUnits(player: client.Player, item_slot: items.SlotPosition, pagenumber: items.PageNumber, count: missing);
                                            purchasedIngredients.Add(ingredient.Material.Id_nb);
                                        }
                                        break;
                                    }
                                }
                            }
                            else if (npc is GuardCurrencyMerchant guardCurrencyMerchant && guardCurrencyMerchant.TradeItems != null)
                            {
                                var merchantitems = DOLDB<DbMerchantItem>.SelectObjects(
                                    DB.Column("ItemListID").IsEqualTo(guardCurrencyMerchant.TradeItems.ItemsListID));

                                foreach (var ingredient in recipeIngredients)
                                {
                                    if (purchasedIngredients.Contains(ingredient.Material.Id_nb))
                                        continue;

                                    foreach (var items in merchantitems)
                                    {
                                        var item = GameServer.Database.FindObjectByKey<DbItemTemplate>(items.ItemTemplateID);
                                        if (item == null || item.Id_nb == "beetle_carapace") continue;
                                        if (item != ingredient.Material) continue;

                                        int playerAmount = 0;
                                        foreach (var pItem in playerItems)
                                        {
                                            if (pItem.Template == ingredient.Material)
                                                playerAmount += pItem.Count;
                                        }

                                        int missing = (ingredient.Count * amount) - playerAmount;
                                        if (missing > 0)
                                        {
                                            guardCurrencyMerchant.OnPlayerBuyUnits(player: client.Player, item_slot: items.SlotPosition, pagenumber: items.PageNumber, count: missing);
                                            purchasedIngredients.Add(ingredient.Material.Id_nb);
                                        }
                                        break;
                                    }
                                }
                            }
                        }

                        DisplayMessage(client, $"Bought missing items to craft {amount}x {recipe.Product.Name}");
                        return;
                    }
                    else
                    {

                        DisplayMessage(client, "No recipe selected, start crafting an item first");
                    }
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
