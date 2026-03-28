using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/inventory/vault/move-to-backpack", "Move selected vault items to backpack", runOnGameLoop: true)]
    public class MoveVaultItemsToBackpack : InGameRouteHandler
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
            MoveVaultItemsToBackpackDto dto = JsonConvert.DeserializeObject<MoveVaultItemsToBackpackDto>(body);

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
 
                await context.Response.WriteAsJsonAsync(new
                {
                    success = true, 
                });
                taskCompletionSource.SetResult();
            }, (context: c, Player, taskCompletionSource, objectIds));

            await taskCompletionSource.Task;
        }
    }

    public class MoveVaultItemsToBackpackDto
    {
        public List<string> objectIds
        {
            get;
            set;
        }
    }
}