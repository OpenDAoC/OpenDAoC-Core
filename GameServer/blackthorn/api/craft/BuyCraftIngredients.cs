using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using log4net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/merchant/buy-ingredients", "Buy craft ingredients")]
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

            /*
            int rhTier = player.GetRealmHonorSkillTier(ERealmHonorSkills.Artisan_CraftBuyIngredients);
            if (rhTier > 0)
            {
                radius = 10000;
            }*/


            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                ushort radius = 500;
                var (player, responseCompletionSource, dto) = state;
                foreach (GameNPC npc in player.GetNPCsInRadius(radius).ToList())
                {
                    if (npc.ClassType != typeof(GameMerchant).FullName) continue;
                    if (npc is GameMerchant merchant)
                    {
                        if (merchant.TradeItems == null)
                        {
                            continue; // Skip this merchant if no trade items
                        }
                        var allMerchantData = merchant.TradeItems.GetAllMerchantData();
                        foreach (MerchantRow row in allMerchantData)
                        {
                            var item = row.DbItemTemplate;
                            if (item == null) continue;
                            int page = row.DbMerchantItem.PageNumber;
                            int slot = row.DbMerchantItem.SlotPosition;

                            foreach (var ingredient in dto.ingredients)
                            {
                                if (item.Id_nb.ToLower() != ingredient.id_nb.ToLower()) continue;
                                if (ingredient.count <= 0)
                                {
                                    continue;
                                }
                                long totalValue = ingredient.count * item.Price;
                                if (player.GetCurrentMoney() < totalValue)
                                {
                                    responseCompletionSource.SetResult(new
                                    {
                                        error = $"You don't have enough money."
                                    });
                                    return;
                                }
                                if (player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) == eInventorySlot.Invalid)
                                {
                                    responseCompletionSource.SetResult(new
                                    {
                                        error = $"Your inventory is full."
                                    });
                                    return;
                                }
                                if (merchant.OnPlayerBuy(
                                    player,
                                    slot,
                                    page,
                                    ingredient.count,
                                    ignoreRangeRequirement: true,
                                    trackTownPurchase: false))
                                {
                                    ingredient.count = 0;
                                }
                            }
                        }
                    }
                }

                var notBought = dto.ingredients.Where(a => a.count >= 1).FirstOrDefault();
                if (notBought != null)
                {
                    responseCompletionSource.SetResult(new
                    {
                        error = $"You are too far away from a merchant which sells the ingredients."
                    });
                    return;
                }

                responseCompletionSource.SetResult(new
                {
                    success = true,
                });
            }, (player, responseCompletionSource, dto));


            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
            await taskCompletionSource.Task;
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
