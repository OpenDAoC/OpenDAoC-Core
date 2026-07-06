using BlackthornLauncher;
using Discord;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/delve-item-from-inventory", "Delve an item from the player's inventory")]
    public class DelveItemFromInventory : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            DelveItemFromInventoryDto dto = JsonConvert.DeserializeObject<DelveItemFromInventoryDto>(body);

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

                    List<string> delveList = new List<string>();
                    player.DelveItem(item, delveList);
                    if (delveList.Count > 0)
                        player.Out.SendCustomTextWindow(item.Name, delveList);

                    if (item is BlackthornPattern pattern)
                    {
                        string token = BlackthornWebSocket.GetClientToken(player.Client);
                        if (!string.IsNullOrEmpty(token))
                        {
                            BlackthornWebSocket.PushOpenWindow(token, new WebSocketMessageDto_OpenWindow
                            {
                                WindowName = "Patterns"
                            }, new
                            {
                                patternObjectId = pattern.ObjectId,
                                patternName = pattern.Name
                            });
                        }
                    }

                    completionSource.SetResult(new
                    {
                        success = true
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

    public class DelveItemFromInventoryDto
    {
        public string objectId
        {
            get;
            set;
        }
    }
}
