using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Services;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/market/buy", "Buy from market")]
    public class BuyItem : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            if (Player == null)
                return;

            if (!CharacterModeRules.CanUseSharedEconomy(Player, true))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Race to 50 characters cannot use the market"
                });
                return;
            }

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

            BuyItemDto dto = JsonConvert.DeserializeObject<BuyItemDto>(body);

            log.Info($"API buy item {dto.objectId} for {dto.price}");
            if (string.IsNullOrEmpty(dto.objectId) || dto.price <= 0)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no objectid"
                });
                return;
            }


            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (Player, objectId, expectedPrice, completionSource) = state;
                BTPlayer player = Player;

                try
                {
                    var cachedResults = Player.TempProperties.GetProperty<List<DbInventoryItem>>("MARKET_SEARCH_RESULTS");
                    if (cachedResults == null)
                    {
                        completionSource.SetResult(new
                        {
                            success = false,
                            error = "No cached results"
                        });
                        return;
                    }
                    var item = cachedResults.FirstOrDefault(a => a.ObjectId == objectId);
                    if (item == null)
                    {
                        completionSource.SetResult(new
                        {
                            success = false,
                            error = "Item not found"
                        });
                        return;
                    } 

                    if (PlayerMarketService.IsListing(item))
                    {
                        bool bought = PlayerMarketService.Buy(player, item, expectedPrice, out string error);
                        completionSource.SetResult(new { success = bought, error });
                        return;
                    }
                    if (item.SellPrice != expectedPrice)
                    {
                        completionSource.SetResult(new { success = false, error = "Price changed; search again" });
                        return;
                    }
                    GameConsignmentMerchant consignmentMerchant = HouseMgr.GetConsignmentByHouseNumber(item.OwnerLot);

                    if (consignmentMerchant == null)
                    {
                        Player.Out.SendMessage("I can't find the consignment merchant for this item!", eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
                        log.Error($"BuyItem ME: Error finding consignment merchant for lot {item.OwnerLot}; {Player.Name}:{Player.Client.Account.Name} trying to buy {item.Name}");
                        completionSource.SetResult(new
                        {
                            success = false,
                            error = "Consignment merchant not found"
                        });
                        return;
                    }
                    Dictionary<int, DbInventoryItem> clientInventory = consignmentMerchant.GetClientInventory(player);
                    eInventorySlot fromClientSlot = eInventorySlot.Invalid;
                    foreach (var kvp in clientInventory)
                    {
                        if (kvp.Value.ObjectId == item.ObjectId)
                        {
                            fromClientSlot = (eInventorySlot)kvp.Key;
                            break;
                        }
                    }
                    if (fromClientSlot == eInventorySlot.Invalid)
                    {
                        completionSource.SetResult(new
                        {
                            success = false,
                            error = "Item not found on CM"
                        });
                        return;
                    }
                    bool success = consignmentMerchant.TryBuyListedItem(player, fromClientSlot, item.ObjectId, expectedPrice, out string purchaseError);
                    completionSource.SetResult(new { success, error = purchaseError });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, dto.objectId, dto.price, completionSource));
             
            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }
    public class BuyItemDto
    {
        public string objectId
        {
            get;
            set;
        }
        public int ownerLot
        {
            get;
            set;
        }
        public int price
        {
            get;
            set;
        }
    }
}
