using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using Discord;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Commands;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/salvage-items", "Buy craft ingredients")]
    public class SalvageItems : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;  

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
             

            SalvageItemsDto dto = JsonConvert.DeserializeObject<SalvageItemsDto>(body);

            //log.Info($"API CreateMacroDto SalvageItemsDto {dto.objectIds.Count} objectIds");
            if (dto.objectIds.Count <= 0)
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
                    var items = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).Where(a => a.OwnerID != null && a.OwnerID == player.InternalID && objectIds.Contains(a.ObjectId)).ToList();
                    player.SalvageItemList(items);

                    List<string> queuedObjectIds = new(items.Count);
                    foreach (DbInventoryItem item in items)
                        queuedObjectIds.Add(item.ObjectId);

                    completionSource.SetResult(new
                    {
                        success = true,
                        objectIds = queuedObjectIds,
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
    [APIRoute(APIMethod.POST, "/cancel-salvage", "Cancel the active salvage")]
    public class CancelSalvage : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, completionSource) = state;

                try
                {
                    bool wasSalvaging = player.IsSalvagingOrRepairing;
                    player.attackComponent.StopSalvagingWhenUnsheathing(player);

                    completionSource.SetResult(new
                    {
                        success = true,
                        cancelled = wasSalvaging
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    public class SalvageItemsDto
    {
        public List<string> objectIds
        {
            get;
            set;
        }
    }
}
