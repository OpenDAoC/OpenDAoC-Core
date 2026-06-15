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


            GameLoopService.Instance.Post(static async state =>
            {
                var (context, Player, taskCompletionSource, objectId) = state;
                BTPlayer player = Player;

                var cachedResults = Player.TempProperties.GetProperty<List<DbInventoryItem>>("MARKET_SEARCH_RESULTS");
                if (cachedResults == null)
                {
                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "No cached results"
                    });
                    taskCompletionSource.SetResult();
                    return;
                }
                var item = cachedResults.FirstOrDefault(a => a.ObjectId == objectId);
                if (item == null)
                {
                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Item not found"
                    });
                    taskCompletionSource.SetResult();
                    return;
                } 

                GameConsignmentMerchant consignmentMerchant = HouseMgr.GetConsignmentByHouseNumber(item.OwnerLot);

                if (consignmentMerchant == null)
                {
                    Player.Out.SendMessage("I can't find the consignment merchant for this item!", eChatType.CT_Merchant, eChatLoc.CL_ChatWindow);
                    log.Error($"BuyItem ME: Error finding consignment merchant for lot {item.OwnerLot}; {Player.Name}:{Player.Client.Account.Name} trying to buy {item.Name}");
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
                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Item not found on CM"
                    });
                    taskCompletionSource.SetResult();
                    return;
                }
                int sellPrice = item.SellPrice;
                int purchasePrice = sellPrice;
                bool usingMarketExplorer = true;
                string sellerOwnerId = (item.OwnerID ?? string.Empty).Replace("-forsale", string.Empty);
                object itemSnapshot = AuditLogService.SnapshotItem(item);

                if (usingMarketExplorer && ServerProperties.Properties.MARKET_FEE_PERCENT > 0)
                    purchasePrice += purchasePrice * ServerProperties.Properties.MARKET_FEE_PERCENT / 100;

                lock (player.Inventory.Lock)
                {
                    if (purchasePrice <= 0)
                    {
                        ChatUtil.SendErrorMessage(player, "This item can't be purchased!");
                        log.Error($"{player.Name}:{player.Client.Account} tried to purchase {item.Name} for consignment merchant on lot {consignmentMerchant.HouseNumber} and purchasePrice was {purchasePrice}.");
                        return;
                    }

                    if (ServerProperties.Properties.CONSIGNMENT_USE_BP)
                    {
                        if (player.BountyPoints < purchasePrice)
                        {
                            ChatUtil.SendSystemMessage(player, "GameMerchant.OnPlayerBuy.YouNeedBP", purchasePrice);
                            return;
                        }
                    }
                    else
                    {
                        if (player.GetCurrentMoney() < purchasePrice)
                        {
                            ChatUtil.SendSystemMessage(player, "GameMerchant.OnPlayerBuy.YouNeed", Money.GetString(purchasePrice));
                            return;
                        }
                    }

                    eInventorySlot toClientSlot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                    if (toClientSlot == eInventorySlot.Invalid)
                    {
                        ChatUtil.SendSystemMessage(player, "GameMerchant.OnPlayerBuy.NotInventorySpace", null);
                        return;
                    }

                    if (ServerProperties.Properties.CONSIGNMENT_USE_BP)
                    {
                        ChatUtil.SendMerchantMessage(player, "GameMerchant.OnPlayerBuy.BoughtBP", item.GetName(1, false), purchasePrice);
                        player.BountyPoints -= purchasePrice;
                        player.Out.SendUpdatePoints();
                    }
                    else
                    {
                        if (player.RemoveMoney(purchasePrice))
                        {
                            InventoryLogging.LogInventoryAction(player, consignmentMerchant, eInventoryActionType.Merchant, purchasePrice);
                            ChatUtil.SendMerchantMessage(player, "GameMerchant.OnPlayerBuy.Bought", item.GetName(1, false), Money.GetString(purchasePrice));
                        }
                        else
                            return;
                    }

                    consignmentMerchant.TotalMoney += sellPrice;

                    if (ServerProperties.Properties.MARKET_ENABLE_LOG)
                        log.Debug($"CM: {player.Name}:{player.Client.Account.Name} purchased '{item.Name}' for {purchasePrice} from consignment merchant on lot {consignmentMerchant.HouseNumber}.");

                    // Send Discord notification to the item owner if they have linked their Discord account
                  //  SendDiscordNotificationToOwner(item, player, purchasePrice);

                    var updatedItems = GameInventoryObjectExtensions.MoveItemInternal(consignmentMerchant, player, fromClientSlot, toClientSlot, (ushort)item.Count);

                    //if (updatedItems.Count > 0)
                    //    GameInventoryObjectExtensions.NotifyObservers(consignmentMerchant, player, _observers, updatedItems);
                } 
                await context.Response.WriteAsJsonAsync(new
                {
                    success = true, 
                });
                var auditDetails = new
                {
                    buyer = AuditLogService.SnapshotPlayer(player),
                    sellerOwnerId,
                    item = itemSnapshot,
                    sellPrice,
                    purchasePrice,
                    marketFeePercent = ServerProperties.Properties.MARKET_FEE_PERCENT,
                    consignmentMerchant = new
					{
						consignmentMerchant.Name,
						consignmentMerchant.HouseNumber,
						consignmentMerchant.InternalID
					}
				};
                AuditLogService.Record(player, AuditLogService.MarketItemBought, auditDetails);
                if (!string.IsNullOrWhiteSpace(sellerOwnerId))
                    AuditLogService.Record(sellerOwnerId, string.Empty, AuditLogService.MarketItemBought, auditDetails);
                taskCompletionSource.SetResult();
            }, (context: c, Player, taskCompletionSource, dto.objectId));
             
            await taskCompletionSource.Task;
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
