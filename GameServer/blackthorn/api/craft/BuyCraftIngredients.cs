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

        /// <summary>How far a merchant may stand and still sell to the crafting window without the
        /// <see cref="EStandingBonus.CraftBuyDistance"/> realm standing step unlock widening it.</summary>
        private const int BaseMerchantRadius = 500;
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

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, responseCompletionSource, dto) = state;

                // A holder of the bonus reaches any merchant in a capital city. Elsewhere the
                // merchant must be within the radius, widened for a holder once sworn.
                List<GameNPC> merchants;
                int radius = BaseMerchantRadius;
                bool anyRange = false;
                if (RealmStandingBonusMgr.GetBonusTier(player: player, bonus: EStandingBonus.CraftBuyDistance) > 0)
                {
                    anyRange = player.CurrentRegion?.IsCapitalCity == true;
                    radius += RealmStandingCatalog.GetCraftBuyDistanceBonus(
                        isSworn: RealmStandingBonusMgr.IsSwornToCurrentRealm(player: player),
                        relicFactor: RelicMgr.GetStandingFactor(player.Realm));
                }

                if (anyRange)
                    merchants = new List<GameNPC>(WorldMgr.GetNPCsFromRegion(player.CurrentRegionID));
                else
                    merchants = player.GetNPCsInRadius((ushort)radius).ToList();

                foreach (GameNPC npc in merchants)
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
                                long totalValue = ingredient.count * item.UnitPrice;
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
                                if (merchant.OnPlayerBuyUnits(player: player, item_slot: slot, pagenumber: page, count: ingredient.count, ignoreRangeRequirement: true))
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
