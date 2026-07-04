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
    [APIRoute(APIMethod.POST, "/use-item", "Trigger an item's charge/use")]
    public class UseItem : InGameRouteHandler
    { 
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            UseItemDto dto = JsonConvert.DeserializeObject<UseItemDto>(body);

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
                var (player, objectId, type, completionSource) = state;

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

                    // Same entry point the client uses; handles potions, charges, cooldowns and messaging.
                    player.UseSlot(item.SlotPosition, type);

                    completionSource.SetResult(new
                    {
                        success = true
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, objectId: dto.objectId, type: dto.type <= 0 ? 1 : dto.type, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    public class UseItemDto
    {
        public string objectId
        {
            get;
            set;
        }

        // 1 = primary charge/use (default), 2 = secondary charge.
        public int type
        {
            get;
            set;
        }
    }
}
