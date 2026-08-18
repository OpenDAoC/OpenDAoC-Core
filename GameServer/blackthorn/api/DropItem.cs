using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler.Client.v168;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/drop-item", "Drop inventory items on the ground after player confirmation")]
    public class DropItem : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            DropItemDto dto = JsonConvert.DeserializeObject<DropItemDto>(body);

            if (dto == null || dto.objectIds == null || dto.objectIds.Count == 0)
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
                    List<DbInventoryItem> items = new();

                    lock (player.Inventory.Lock)
                    {
                        foreach (DbInventoryItem inventoryItem in player.Inventory.AllItems)
                        {
                            if (objectIds.Contains(inventoryItem.ObjectId))
                                items.Add(inventoryItem);
                        }
                    }

                    if (items.Count == 0)
                    {
                        completionSource.SetResult(new
                        {
                            success = false,
                            error = "items not found"
                        });
                        return;
                    }

                    // Ask the player to confirm; the actual dropping happens in the callback if they accept.
                    player.Out.SendCustomDialog(
                        $"Are you sure you want to drop the {items.Count} selected item(s)?",
                        (confirmingPlayer, response) =>
                        {
                            if (response != 1)
                                return;

                            // Shared with the move-item packet handler so dropping behaves identically.
                            foreach (DbInventoryItem item in items)
                                PlayerMoveItemRequestHandler.DropItem(confirmingPlayer, (eInventorySlot)item.SlotPosition);
                        });

                    completionSource.SetResult(new
                    {
                        success = true,
                        message = "confirmation sent"
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, objectIds: dto.objectIds, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    public class DropItemDto
    {
        public List<string> objectIds
        {
            get;
            set;
        }
    }
}
