using System;
using System.IO;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/move-item-from-inventory", "Move an inventory item to another slot")]
    public class MoveItemFromInventory : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            MoveItemFromInventoryDto dto = JsonConvert.DeserializeObject<MoveItemFromInventoryDto>(body);

            if (dto == null || string.IsNullOrEmpty(dto.objectId))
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
                var (player, objectId, slot, count, completionSource) = state;

                try
                {
                    DbInventoryItem item = null;

                    lock (player.Inventory.Lock)
                    {
                        foreach (DbInventoryItem inventoryItem in player.Inventory.AllItems)
                        {
                            if (inventoryItem.ObjectId == objectId)
                            {
                                item = inventoryItem;
                                break;
                            }
                        }
                    }

                    if (item == null)
                    {
                        completionSource.SetResult(new
                        {
                            success = false,
                            error = "item not found"
                        });
                        return;
                    }

                    int moveCount = count ?? item.Count;
                    bool moved = player.Inventory.MoveItem((eInventorySlot)item.SlotPosition, (eInventorySlot)slot, moveCount);

                    completionSource.SetResult(new
                    {
                        success = moved
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, objectId: dto.objectId, slot: dto.slot, count: dto.count, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    public class MoveItemFromInventoryDto
    {
        public string objectId
        {
            get;
            set;
        }

        public int slot
        {
            get;
            set;
        }

        public int? count
        {
            get;
            set;
        }
    }
}
