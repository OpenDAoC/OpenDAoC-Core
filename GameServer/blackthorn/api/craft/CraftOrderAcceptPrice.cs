using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/craft/order/acceptPrice", "Accept a pending price quote and escrow payment")]
    public class CraftOrderAcceptPrice : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Unauthorized" });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Unauthorized" });
                return;
            }

            if (!CharacterModeRules.CanUseSharedCrafting(player, true))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Race to 50 characters cannot use craft orders" });
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            CraftOrderAcceptPriceDto dto;
            try { dto = JsonConvert.DeserializeObject<CraftOrderAcceptPriceDto>(body); }
            catch { dto = null; }

            if (dto == null || string.IsNullOrWhiteSpace(dto.orderId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing required fields" });
                return;
            }

            string orderId = dto.orderId;

            var orderLock = CraftOrderHelper.GetOrderLock(orderId);
            await orderLock.WaitAsync();
            try
            {
                var responseCompletionSource = new TaskCompletionSource<object>();
                GameLoopService.Instance.Post(static state =>
                {
                    var (owner, responseCompletionSource, orderId2, orderLock2) = state;
                    try
                    {
                        DbCraftOrder order = GameServer.Database.FindObjectByKey<DbCraftOrder>(orderId2);

                        if (order == null || !string.Equals(order.OrdererName, owner.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            responseCompletionSource.SetResult(new { success = false, error = "Order not found" });
                            return;
                        }

                        if (order.Status != "open")
                        {
                            responseCompletionSource.SetResult(new { success = false, error = "Order is not open" });
                            return;
                        }

                        if (order.PendingPrice <= 0)
                        {
                            responseCompletionSource.SetResult(new { success = false, error = "No pending price quote on this order" });
                            return;
                        }

                        long price = order.PendingPrice;
                        string crafterName = order.PendingPriceCrafterName;
                        string crafterObjectId = order.PendingPriceCrafterId;

                        if (owner.GetCurrentMoney() < price)
                        {
                            responseCompletionSource.SetResult(new { success = false, error = "Insufficient funds" });
                            return;
                        }

                        if (!owner.RemoveMoney(price))
                        {
                            responseCompletionSource.SetResult(new { success = false, error = "Insufficient funds" });
                            return;
                        }

                        InventoryLogging.LogInventoryAction(owner, owner, eInventoryActionType.Other, price);

                        var now = DateTime.UtcNow;
                        order.TotalEscrowed = price;
                        order.Status = "assigned";
                        order.AssignedTo = crafterName;
                        order.AssignedAt = now;
                        order.PendingPrice = 0;
                        order.PendingPriceCrafterId = null;
                        order.PendingPriceCrafterName = null;
                        order.UpdatedAt = now;
                        GameServer.Database.SaveObject(order);

                        // Notify crafter if online, otherwise queue for delivery on login.
                        string crafterMsg = $"[Craft Orders] Your price quote for '{order.ItemName}' was accepted! Please craft and deliver the item.";
                        GamePlayer crafterPlayer = ClientService.Instance.GetPlayerByExactName(crafterName);
                        if (crafterPlayer != null)
                        {
                            crafterPlayer.Out.SendMessage(crafterMsg, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                        else if (!string.IsNullOrEmpty(crafterObjectId))
                        {
                            PendingIngameMessageService.QueueSystemMessage(crafterObjectId, "craft_order", crafterMsg);
                        }

                        // Confirm to the orderer that their acceptance went through
                        owner.Out.SendMessage(
                            $"[Craft Orders] You accepted {crafterName}'s quote of {Money.GetString(price)} for '{order.ItemName}'. {crafterName} will now craft and deliver the item.",
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);

                        responseCompletionSource.SetResult(new { success = true });
                    }
                    catch (Exception ex)
                    {
                        log.Error("CraftOrderAcceptPrice error", ex);
                        responseCompletionSource.SetResult(new { success = false, error = "Internal server error" });
                    }
                    finally
                    {
                        CraftOrderHelper.ReleaseOrderLock(orderId2, orderLock2);
                    }
                }, (player, responseCompletionSource, orderId, orderLock));

                await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
                taskCompletionSource.SetResult();
            }
            catch (Exception ex)
            {
                log.Error("CraftOrderAcceptPrice outer error", ex);
                CraftOrderHelper.ReleaseOrderLock(orderId, orderLock);
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
            }
        }

        public sealed class CraftOrderAcceptPriceDto
        {
            public string orderId { get; set; }
        }
    }
}
