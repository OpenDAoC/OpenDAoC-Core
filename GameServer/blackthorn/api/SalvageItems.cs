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
    [APIRoute(APIMethod.POST, "/salvage-items", "Buy craft ingredients", runOnGameLoop: true)]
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

            GameLoopService.PostBeforeTick(static async state =>
            {
                var (context, player, taskCompletionSource, objectIds) = state;
                var items = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).Where(a => objectIds.Contains(a.ObjectId)).ToList();
                Console.WriteLine("Salvaging " + items.Count + " items");
                player.SalvageItemList(items);

                await context.Response.WriteAsJsonAsync(new
                {
                    success = true,
                });
                taskCompletionSource.SetResult();
            }, (context: c, Player, taskCompletionSource, objectIds: dto.objectIds));


            await taskCompletionSource.Task;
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
