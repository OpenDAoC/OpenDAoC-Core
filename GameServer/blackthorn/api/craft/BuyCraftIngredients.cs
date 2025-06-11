using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/merchant/buy-ingredients", "Buy craft ingredients", runOnGameLoop: true)]
    public class BuyCraftIngredients : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            BuyCraftIngredientsDto dto = JsonConvert.DeserializeObject<BuyCraftIngredientsDto>(body);

            log.Info($"API CreateMacroDto BuyCraftIngredients {dto.ingredients.Count} ingredients");
            if (dto.ingredients == null || dto.ingredients.Count == 0)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "missing data"
                });
                return;
            }
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }

            ushort radius = 500;
            int rhTier = player.GetRealmHonorSkillTier(ERealmHonorSkills.Artisan_CraftBuyIngredients);
            if (rhTier > 0)
            {
                radius = 10000;
            }
            foreach (GameNPC npc in player.GetNPCsInRadius(radius))
            {
                if (npc is GameMerchant merchant)
                {
                    if (merchant.TradeItems == null)
                    {
                        Console.WriteLine(merchant.Name + " Merchant has no trade items available.");
                        continue; // Skip this merchant if no trade items
                    }

                    for (int page = 0; page < 5; page++)
                    {
                        var pageItems = merchant.TradeItems.GetItemsInPage(page);
                        for (int i = 0; i < 50; i++)
                        {
                            {
                                if (!pageItems.Contains((int)i))
                                {
                                    continue;
                                }

                                var item = (DbItemTemplate)pageItems[(int)i];
                                foreach (var ingredient in dto.ingredients)
                                {
                                    if (item.Id_nb.ToLower() != ingredient.id_nb.ToLower()) continue;
                                    Console.WriteLine($"Ingredient {ingredient.id_nb} - count {ingredient.count}");
                                    if (ingredient.count <= 0)
                                    {
                                        continue;
                                    }
                                    long totalValue = ingredient.count * item.Price;
                                    if (player.GetCurrentMoney() < totalValue)
                                    {
                                        await c.Response.WriteAsJsonAsync(new
                                        {
                                            error = $"You don't have enough money."
                                        });
                                        return;
                                    }
                                    if (player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) == eInventorySlot.Invalid)
                                    {
                                        await c.Response.WriteAsJsonAsync(new
                                        {
                                            error = $"Your inventory is full."
                                        });
                                        return;
                                    }
                                    if (merchant.OnPlayerBuy(player, i, page, ingredient.count, true))
                                    {
                                        Console.WriteLine($"Bought!");
                                        ingredient.count = 0;
                                    }
                                }
                            }
                        }
                    }
                }
            }

            var notBought = dto.ingredients.Where(a => a.count >= 1).FirstOrDefault();
            if (notBought != null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    error = $"You are too far away from a merchant which sells the ingredients."
                });
                return;
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }
    public class BuyCraftIngredientsDto
    {
        public List<BuyCraftIngredientsDtoIngredient> ingredients
        {
            get;
            set;
        }
    }
    public class BuyCraftIngredientsDtoIngredient
    {
        public string id_nb
        {
            get;
            set;
        }
        public int count
        {
            get;
            set;
        }
    }
}
