using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/sell-items", "Sell selected backpack items to a nearby merchant")]
    public class SellItems : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
            {
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            SellItemsDto dto = JsonConvert.DeserializeObject<SellItemsDto>(body);

            if (dto?.objectIds == null || dto.objectIds.Count == 0)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "missing data"
                });
                return;
            }

            List<string> objectIds = dto.objectIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (objectIds.Count == 0)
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
                var (player, objectIds, completionSource) = state;

                try
                {
                    var objectIdSet = new HashSet<string>(objectIds, StringComparer.OrdinalIgnoreCase);

                    GameMerchant merchant = player
                        .GetNPCsInRadius((ushort)ServerProperties.Properties.WORLD_PICKUP_DISTANCE)
                        .OfType<GameMerchant>()
                        .OrderBy(npc => npc.GetDistanceTo(player))
                        .FirstOrDefault();

                    if (merchant == null)
                    {
                        completionSource.SetResult(new
                        {
                            success = false,
                            error = "You must be near a merchant to sell items."
                        });
                        player.Out.SendMessage("You must be near a merchant to sell items.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    List<DbInventoryItem> items = player.Inventory
                        .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                        .Where(item => item.OwnerID != null && item.OwnerID == player.InternalID && objectIdSet.Contains(item.ObjectId))
                        .ToList();

                    if (items.Count == 0)
                    {
                        completionSource.SetResult(new
                        {
                            success = false,
                            error = "No matching backpack items found."
                        });
                        return;
                    }

                    int soldCount = 0;
                    int unsoldCount = 0;
                    long totalReceived = 0;

                    foreach (DbInventoryItem item in items)
                    {
                        long moneyBefore = player.GetCurrentMoney();
                        merchant.OnPlayerSell(player, item);

                        bool itemStillPresent = player.Inventory
                            .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                            .Any(current => current.ObjectId == item.ObjectId);

                        if (itemStillPresent)
                        {
                            unsoldCount++;
                            continue;
                        }

                        soldCount++;
                        long moneyReceived = Math.Max(0, player.GetCurrentMoney() - moneyBefore);
                        totalReceived += moneyReceived;

                        if (AuditLogService.IsHighUtility(item))
                        {
                            AuditLogService.Record(player, AuditLogService.HighUtilityItemSoldToMerchant, new
                            {
                                player = AuditLogService.SnapshotPlayer(player),
							    merchant = new
							    {
								    id = merchant.InternalID,
								    merchant.Name
							    },
                                item = AuditLogService.SnapshotItem(item),
                                moneyReceived
                            });
                        }
                    }

                    if (soldCount == 0)
                    {
                        completionSource.SetResult(new
                        {
                            success = false,
                            error = "No selected items could be sold."
                        });
                        return;
                    }

                    completionSource.SetResult(new
                    {
                        success = true,
                        soldCount,
                        unsoldCount,
                        totalReceived,
                        totalReceivedString = Money.GetString(totalReceived)
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, objectIds, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    public class SellItemsDto
    {
        public List<string> objectIds
        {
            get;
            set;
        }
    }
}
