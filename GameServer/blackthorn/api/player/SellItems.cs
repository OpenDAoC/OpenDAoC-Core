using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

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

            GameLoopService.Instance.Post(static async state =>
            {
                var (context, player, taskCompletionSource, objectIds) = state;
                var objectIdSet = new HashSet<string>(objectIds, StringComparer.OrdinalIgnoreCase);

                GameMerchant merchant = player
                    .GetNPCsInRadius((ushort)ServerProperties.Properties.WORLD_PICKUP_DISTANCE)
                    .OfType<GameMerchant>()
                    .OrderBy(npc => npc.GetDistanceTo(player))
                    .FirstOrDefault();

                if (merchant == null)
                {
                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "You must be near a merchant to sell items."
                    });
                    taskCompletionSource.SetResult();
                    return;
                }

                List<DbInventoryItem> items = player.Inventory
                    .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                    .Where(item => item.OwnerID != null && item.OwnerID == player.InternalID && objectIdSet.Contains(item.ObjectId))
                    .ToList();

                if (items.Count == 0)
                {
                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "No matching backpack items found."
                    });
                    taskCompletionSource.SetResult();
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
                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "No selected items could be sold."
                    });
                    taskCompletionSource.SetResult();
                    return;
                }

                await context.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    soldCount,
                    unsoldCount,
                    totalReceived,
                    totalReceivedString = Money.GetString(totalReceived)
                });
                taskCompletionSource.SetResult();
            }, (context: c, Player, taskCompletionSource, objectIds));

            await taskCompletionSource.Task;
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
