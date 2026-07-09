using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Housing;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/start-trade", "Start a trade with the current target and offer money and items. Will hand first item to NPC")]
    public class StartTrade : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            StartTradeDto dto = JsonConvert.DeserializeObject<StartTradeDto>(body);

            if (dto == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "missing data"
                });
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, money, objectIds, completionSource) = state;

                try
                {
                    // If the player is inside a house and not targeting another player, treat a money offer as a rent payment into the lockbox and ignore any items.
                    if (player.CurrentHouse is House house && player.TargetObject is not GamePlayer)
                    {
                        if (money <= 0)
                        {
                            completionSource.SetResult(new
                            {
                                success = false,
                                error = "no money to pay rent"
                            });
                            return;
                        }

                        if (!house.CanPayRent(player))
                        {
                            completionSource.SetResult(new
                            {
                                success = false,
                                error = "no permission to pay rent"
                            });
                            return;
                        }

                        long maxLockbox = HouseMgr.GetRentByModel(house.Model) * ServerProperties.Properties.RENT_LOCKBOX_PAYMENTS;
                        long roomInLockbox = maxLockbox - house.KeptMoney;

                        if (roomInLockbox <= 0)
                        {
                            completionSource.SetResult(new
                            {
                                success = false,
                                error = "lockbox is full"
                            });
                            return;
                        }

                        long moneyToAdd = Math.Min(money, roomInLockbox);

                        // Replicate the in-game rent-drop flow: stash the pending payment and prompt the player to confirm.
                        player.TempProperties.SetProperty(HousingConstants.MoneyForHouseRent, moneyToAdd);
                        player.TempProperties.SetProperty(HousingConstants.HouseForHouseRent, house);
                        player.Out.SendHousePayRentDialog($"Pay rent with {Money.GetString(moneyToAdd)}?");

                        completionSource.SetResult(new
                        {
                            success = true,
                            rentPrompt = moneyToAdd
                        });
                        return;
                    }

                    List<DbInventoryItem> items = player.Inventory
                        .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                        .Where(a => a.OwnerID != null && a.OwnerID == player.InternalID && objectIds != null && objectIds.Contains(a.ObjectId))
                        .ToList();

                    // Giving an item to an NPC: replicate the drag'n'drop flow, but only with the first item.
                    if (player.TargetObject is GameNPC npc)
                    {
                        if (items.Count == 0)
                        {
                            completionSource.SetResult(new
                            {
                                success = false,
                                error = "no items to give"
                            });
                            return;
                        }

                        DbInventoryItem item = items[0];

                        // See if any event handlers will handle this move (single items only, matching the packet handler).
                        if (item.Count == 1)
                        {
                            player.Notify(GamePlayerEvent.GiveItem, player, new GiveItemEventArgs(player, npc, item));

                            // If the item has been consumed by the event handlers, we're done.
                            if (item.OwnerID == null)
                            {
                                completionSource.SetResult(new
                                {
                                    success = true
                                });
                                return;
                            }
                        }

                        completionSource.SetResult(new
                        {
                            success = npc.ReceiveItem(player, item)
                        });
                        return;
                    }

                    if (player.TargetObject is not GamePlayer target || target == player)
                    {
                        completionSource.SetResult(new
                        {
                            success = false,
                            error = "target is not a player"
                        });
                        return;
                    }

                    // The first ReceiveTrade* call opens the trade window with the target; the rest add to it.
                    foreach (DbInventoryItem item in items)
                        target.ReceiveTradeItem(player, item);

                    if (money > 0)
                        target.ReceiveTradeMoney(player, money);

                    completionSource.SetResult(new
                    {
                        success = player.TradeWindow != null
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, money: dto.money, objectIds: dto.objectIds, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    public class StartTradeDto
    {
        public long money
        {
            get;
            set;
        }

        public List<string> objectIds
        {
            get;
            set;
        }
    }
}
