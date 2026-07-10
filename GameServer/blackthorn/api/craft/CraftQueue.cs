using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Commands;
using DOL.GS.GameEvents;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/craft-queue", "craft queue")]
    public class CraftQueue : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
             
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            CraftQueueDto dto = JsonConvert.DeserializeObject<CraftQueueDto>(body);
             
            if (dto.queue == null || dto.queue.Count == 0)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "missing data"
                });
                return;
            }
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }

            player.TempProperties.SetProperty(CraftAction.CRAFT_QUEUE_AUTO_RETRY, dto.retry);

            List<DbCraftedItem> craftedItems = new List<DbCraftedItem>();
            foreach (var queueItem in dto.queue)
            {
                string key = $"{queueItem.id_nb}_{queueItem.crafting_skill_type}";
                if (DumpCraftingData.CraftedItemsCache.TryGetValue(key, out DbCraftedItem craftedItem))
                {
                    craftedItems.Add(craftedItem);
                }
            }
            player.TempProperties.SetProperty(CraftAction.CRAFT_QUEUE_DB_ITEMS, craftedItems);


            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, responseCompletionSource, craftedItems) = state;
                player.CraftItemList(craftedItems.Select(a => ushort.Parse(a.CraftedItemID)).ToList());
                responseCompletionSource.SetResult(new
                {
                    success = true,
                    crafting = player.craftComponent.CraftState
                });
            }, (player, responseCompletionSource, craftedItems));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
            await taskCompletionSource.Task;
        }
    }
    public class CraftQueueDto
    {
        public List<CraftQueueItemDto> queue
        {
            get;
            set;
        }
        public bool retry
        {
            get;
            set;
        }
    }
    public class CraftQueueItemDto
    {
        public string id_nb
        {
            get;
            set;
        }
        public int crafting_skill_type
        {
            get;
            set;
        }
    }
}
