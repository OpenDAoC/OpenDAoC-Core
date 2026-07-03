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
    [APIRoute(APIMethod.POST, "/craft/order/cancel", "Cancel an open or assigned craft order and receive refund")]
    public class CraftOrderCancel : InGameRouteHandler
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

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            CraftOrderCancelDto dto;
            try { dto = JsonConvert.DeserializeObject<CraftOrderCancelDto>(body); }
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
                DbCraftOrder order = GameServer.Database.FindObjectByKey<DbCraftOrder>(orderId);

                if (order == null
                    || !string.Equals(order.OrdererName, player.Name, StringComparison.OrdinalIgnoreCase))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Order not found" });
                    return;
                }

                string assignedCrafterName = null;
                string assignedCrafterObjectId = null;
                long refundAmount = order.TotalEscrowed;

                if (order.Status == "assigned")
                {
                    assignedCrafterName = order.AssignedTo;

                    if (!string.IsNullOrWhiteSpace(assignedCrafterName))
                    {
                        assignedCrafterObjectId = GameServer.Database.SelectObject<DbCoreCharacter>(
                            DB.Column("Name").IsEqualTo(assignedCrafterName))?.ObjectId;
                    }
                }
                else if (order.Status != "open")
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Order cannot be cancelled" });
                    return;
                }

                // Mark cancelled first (before game-loop refund) to prevent double-cancel races.
                order.Status = "cancelled";
                order.UpdatedAt = DateTime.UtcNow;
                GameServer.Database.SaveObject(order);

                // Refund money via game loop (player must be online — InGameRouteHandler guarantees this).
                var responseCompletionSource = new TaskCompletionSource<object>();
                GameLoopService.Instance.Post(static state =>
                {
                    var (p, responseCompletionSource, refund, crafterName, crafterObjectId, itemName) = state;
                    try
                    {
                        if (refund > 0)
                        {
                            p.AddMoney(EMoneySource.Trade, refund);
                            InventoryLogging.LogInventoryAction(p, p, eInventoryActionType.Other, refund);
                        }

                        if (!string.IsNullOrWhiteSpace(crafterName))
                        {
                            try
                            {
                                string crafterMsg = $"[Craft Orders] {p.Name} cancelled the assigned order for '{itemName}'." +
                                    (refund > 0 ? $" Escrow of {Money.GetString(refund)} was returned to the buyer." : "");
                                GamePlayer crafterPlayer = ClientService.Instance.GetPlayerByExactName(crafterName);
                                if (crafterPlayer != null)
                                {
                                    crafterPlayer.Out.SendMessage(crafterMsg, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                }
                                else if (!string.IsNullOrEmpty(crafterObjectId))
                                {
                                    PendingIngameMessageService.QueueSystemMessage(crafterObjectId, "craft_order", crafterMsg);
                                }
                            }
                            catch (Exception ex)
                            {
                                log.Error("CraftOrderCancel notification error", ex);
                            }
                        }

                        responseCompletionSource.SetResult(new { success = true, copperRefunded = refund });
                    }
                    catch (Exception ex)
                    {
                        log.Error("CraftOrderCancel game-loop error", ex);
                        responseCompletionSource.SetResult(new { success = false, error = "Internal server error" });
                    }
                }, (player, responseCompletionSource, refundAmount, assignedCrafterName, assignedCrafterObjectId, order.ItemName));

                await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
                taskCompletionSource.SetResult();
            }
            catch (Exception ex)
            {
                log.Error("CraftOrderCancel error", ex);
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
            }
            finally
            {
                CraftOrderHelper.ReleaseOrderLock(orderId, orderLock);
            }
        }

        public sealed class CraftOrderCancelDto
        {
            public string orderId { get; set; }
        }
    }
}
