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
    [APIRoute(APIMethod.POST, "/self-craft", "Open self-craft on an item in the player's inventory")]
    public class SelfCraft : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            SelfCraftDto dto = JsonConvert.DeserializeObject<SelfCraftDto>(body);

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
                var (player, objectId, completionSource) = state;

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

                    bool opened = player.OpenSelfCraft(item);

                    completionSource.SetResult(new
                    {
                        success = opened
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, objectId: dto.objectId, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    public class SelfCraftDto
    {
        public string objectId
        {
            get;
            set;
        }
    }
}
