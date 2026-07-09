using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    // Shared helpers for the consignment merchant (CM) action routes. Every action targets the CM the
    // player currently has selected in-game and requires permission to manage its items.
    internal static class ConsignmentMerchantApi
    {
        public static bool TryGetTargetMerchant(GamePlayer player, out GameConsignmentMerchant merchant)
        {
            merchant = player.TargetObject as GameConsignmentMerchant;
            return merchant != null && merchant.HasPermissionToMove(player);
        }

        public static bool TryGetTargetMerchantForWithdraw(GamePlayer player, out GameConsignmentMerchant merchant)
        {
            merchant = player.TargetObject as GameConsignmentMerchant;
            return merchant != null && merchant.HasPermissionToWithdraw(player);
        }

        public static DbInventoryItem FindItemInMerchant(GamePlayer player, GameConsignmentMerchant merchant, string objectId)
        {
            foreach (DbInventoryItem item in merchant.GetClientInventory(player).Values)
            {
                if (item.ObjectId == objectId)
                    return item;
            }

            return null;
        }

        public static DbInventoryItem FindItemInInventory(GamePlayer player, string objectId)
        {
            lock (player.Inventory.Lock)
            {
                foreach (DbInventoryItem item in player.Inventory.AllItems)
                {
                    if (item.ObjectId == objectId)
                        return item;
                }
            }

            return null;
        }

        public static bool IsConsignmentSlot(int dbSlot)
        {
            return dbSlot >= (int) eInventorySlot.Consignment_First && dbSlot <= (int) eInventorySlot.Consignment_Last;
        }

        public static eInventorySlot ToClientSlot(GameConsignmentMerchant merchant, int dbSlot)
        {
            return (eInventorySlot) (dbSlot - merchant.FirstDbSlot + (int) merchant.FirstClientSlot);
        }

        // CM moves and price changes require the merchant to be the player's active inventory object.
        // Swap it in for the duration of the action and restore it afterward.
        public static bool WithActiveMerchant(GamePlayer player, GameConsignmentMerchant merchant, Func<bool> action)
        {
            IGameInventoryObject previous = player.ActiveInventoryObject;
            player.ActiveInventoryObject = merchant;

            try
            {
                return action();
            }
            finally
            {
                player.ActiveInventoryObject = previous;
            }
        }

        public static async Task<string> ReadBodyAsync(HttpContext c)
        {
            using StreamReader reader = new(c.Request.Body);
            return await reader.ReadToEndAsync();
        }
    }

    [APIRoute(APIMethod.POST, "/consignment-merchant/set-price", "Set the sell price on one or more items in the targeted consignment merchant")]
    public class SetConsignmentPrice : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            SetPriceDto dto = JsonConvert.DeserializeObject<SetPriceDto>(await ConsignmentMerchantApi.ReadBodyAsync(c));

            if (dto == null || dto.objectIds == null || dto.objectIds.Count == 0 || dto.price < 0 || dto.price > int.MaxValue)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "missing data" });
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, dto, completionSource) = state;

                try
                {
                    if (!ConsignmentMerchantApi.TryGetTargetMerchant(player, out GameConsignmentMerchant merchant))
                    {
                        completionSource.SetResult(new { success = false, error = "You must target a consignment merchant you can manage." });
                        player.Out.SendMessage("You must have a consignment merchant targeted to set prices.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    uint price = (uint) dto.price;
                    List<object> results = new(dto.objectIds.Count);

                    ConsignmentMerchantApi.WithActiveMerchant(player, merchant, () =>
                    {
                        foreach (string objectId in dto.objectIds)
                        {
                            DbInventoryItem item = ConsignmentMerchantApi.FindItemInMerchant(player, merchant, objectId);

                            if (item == null)
                            {
                                results.Add(new { objectId, success = false, error = "item not found" });
                                continue;
                            }

                            int relativeSlot = item.SlotPosition - merchant.FirstDbSlot;
                            bool ok = merchant.SetSellPrice(player, (eInventorySlot) relativeSlot, price);
                            results.Add(new { objectId, success = ok });
                        }

                        return true;
                    });

                    completionSource.SetResult(new { success = true, results });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, dto, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }

        public class SetPriceDto
        {
            public List<string> objectIds { get; set; }
            public long price { get; set; }
        }
    }

    [APIRoute(APIMethod.POST, "/consignment-merchant/add-item", "Move an inventory item into the targeted consignment merchant and set its price")]
    public class AddConsignmentItem : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            AddItemDto dto = JsonConvert.DeserializeObject<AddItemDto>(await ConsignmentMerchantApi.ReadBodyAsync(c));

            if (dto == null || string.IsNullOrEmpty(dto.objectId) || !ConsignmentMerchantApi.IsConsignmentSlot(dto.slot) || dto.price < 0 || dto.price > int.MaxValue)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "missing data" });
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, dto, completionSource) = state;

                try
                {
                    if (!ConsignmentMerchantApi.TryGetTargetMerchant(player, out GameConsignmentMerchant merchant))
                    {
                        completionSource.SetResult(new { success = false, error = "You must target a consignment merchant you can manage." });
                        player.Out.SendMessage("You must have a consignment merchant targeted to add items to it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    DbInventoryItem item = ConsignmentMerchantApi.FindItemInInventory(player, dto.objectId);

                    if (item == null)
                    {
                        completionSource.SetResult(new { success = false, error = "item not found" });
                        return;
                    }

                    int sourceSlot = item.SlotPosition;
                    eInventorySlot toClientSlot = ConsignmentMerchantApi.ToClientSlot(merchant, dto.slot);

                    bool moved = ConsignmentMerchantApi.WithActiveMerchant(player, merchant, () =>
                    {
                        if (!merchant.MoveItem(player, (eInventorySlot) sourceSlot, toClientSlot, (ushort) item.Count))
                            return false;

                        merchant.SetSellPrice(player, (eInventorySlot) (dto.slot - merchant.FirstDbSlot), (uint) dto.price);
                        return true;
                    });

                    // The CM side is pushed to all viewers by the merchant state; refresh the acting player's
                    // emptied inventory slot here.
                    if (moved)
                        player.WebSocket.SendUpdateInventorySlots(new[] { (eInventorySlot) sourceSlot });

                    completionSource.SetResult(new { success = moved });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, dto, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }

        public class AddItemDto
        {
            public string objectId { get; set; }
            public int slot { get; set; } // Target CM DB slot (2000-2099).
            public long price { get; set; }
        }
    }

    [APIRoute(APIMethod.POST, "/consignment-merchant/move-item", "Move an item to a different slot within the targeted consignment merchant")]
    public class MoveConsignmentItem : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            MoveItemDto dto = JsonConvert.DeserializeObject<MoveItemDto>(await ConsignmentMerchantApi.ReadBodyAsync(c));

            if (dto == null || string.IsNullOrEmpty(dto.objectId) || !ConsignmentMerchantApi.IsConsignmentSlot(dto.slot))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "missing data" });
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, dto, completionSource) = state;

                try
                {
                    if (!ConsignmentMerchantApi.TryGetTargetMerchant(player, out GameConsignmentMerchant merchant))
                    {
                        completionSource.SetResult(new { success = false, error = "You must target a consignment merchant you can manage." });
                        player.Out.SendMessage("You must have a consignment merchant targeted to move its items.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    DbInventoryItem item = ConsignmentMerchantApi.FindItemInMerchant(player, merchant, dto.objectId);

                    if (item == null)
                    {
                        completionSource.SetResult(new { success = false, error = "item not found" });
                        return;
                    }

                    eInventorySlot fromClientSlot = ConsignmentMerchantApi.ToClientSlot(merchant, item.SlotPosition);
                    eInventorySlot toClientSlot = ConsignmentMerchantApi.ToClientSlot(merchant, dto.slot);

                    bool moved = ConsignmentMerchantApi.WithActiveMerchant(player, merchant,
                        () => merchant.MoveItem(player, fromClientSlot, toClientSlot, (ushort) item.Count));

                    completionSource.SetResult(new { success = moved });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, dto, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }

        public class MoveItemDto
        {
            public string objectId { get; set; }
            public int slot { get; set; } // Destination CM DB slot (2000-2099).
        }
    }

    [APIRoute(APIMethod.POST, "/consignment-merchant/remove-item", "Take an item back from the targeted consignment merchant into the player's inventory")]
    public class RemoveConsignmentItem : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            RemoveItemDto dto = JsonConvert.DeserializeObject<RemoveItemDto>(await ConsignmentMerchantApi.ReadBodyAsync(c));

            if (dto == null || string.IsNullOrEmpty(dto.objectId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "missing data" });
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, dto, completionSource) = state;

                try
                {
                    if (!ConsignmentMerchantApi.TryGetTargetMerchant(player, out GameConsignmentMerchant merchant))
                    {
                        completionSource.SetResult(new { success = false, error = "You must target a consignment merchant you can manage." });
                        player.Out.SendMessage("You must have a consignment merchant targeted to remove items from it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    DbInventoryItem item = ConsignmentMerchantApi.FindItemInMerchant(player, merchant, dto.objectId);

                    if (item == null)
                    {
                        completionSource.SetResult(new { success = false, error = "item not found" });
                        return;
                    }

                    eInventorySlot fromClientSlot = ConsignmentMerchantApi.ToClientSlot(merchant, item.SlotPosition);
                    eInventorySlot toClientSlot = dto.slot.HasValue
                        ? (eInventorySlot) dto.slot.Value
                        : player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                    if (toClientSlot == eInventorySlot.Invalid)
                    {
                        completionSource.SetResult(new { success = false, error = "no inventory space" });
                        return;
                    }

                    bool moved = ConsignmentMerchantApi.WithActiveMerchant(player, merchant,
                        () => merchant.MoveItem(player, fromClientSlot, toClientSlot, (ushort) item.Count));

                    // The CM side is pushed to all viewers by the merchant state; refresh the acting player's
                    // filled inventory slot here.
                    if (moved)
                        player.WebSocket.SendUpdateInventorySlots(new[] { toClientSlot });

                    completionSource.SetResult(new { success = moved });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, dto, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }

        public class RemoveItemDto
        {
            public string objectId { get; set; }
            public int? slot { get; set; } // Optional target backpack slot; first empty slot is used when omitted.
        }
    }

    [APIRoute(APIMethod.POST, "/consignment-merchant/withdraw-money", "Withdraw money held by the targeted consignment merchant; withdraws all when no amount is given")]
    public class WithdrawConsignmentMoney : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            WithdrawMoneyDto dto = JsonConvert.DeserializeObject<WithdrawMoneyDto>(await ConsignmentMerchantApi.ReadBodyAsync(c));

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, dto, completionSource) = state;

                try
                {
                    if (!ConsignmentMerchantApi.TryGetTargetMerchantForWithdraw(player, out GameConsignmentMerchant merchant))
                    {
                        completionSource.SetResult(new { success = false, error = "You must target a consignment merchant you can withdraw from." });
                        player.Out.SendMessage("You must have a consignment merchant targeted to withdraw money from it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    // A null/absent or non-positive amount withdraws everything.
                    long requestedAmount = dto?.amount ?? 0;
                    long withdrawn = merchant.WithdrawMoney(player, requestedAmount);

                    completionSource.SetResult(new { success = true, withdrawn, remaining = merchant.TotalMoney });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, dto, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }

        public class WithdrawMoneyDto
        {
            public long? amount { get; set; } // Optional amount to withdraw; all held money is withdrawn when omitted or <= 0.
        }
    }
}
