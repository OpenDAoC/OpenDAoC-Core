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
    [APIRoute(APIMethod.POST, "/toggle-lock", "Toggle the locked state of the given inventory items")]
    public class ToggleItemLock : InGameRouteHandler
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
            ToggleItemLockDto dto = JsonConvert.DeserializeObject<ToggleItemLockDto>(body);

            List<string> objectIds = [];

            if (dto?.objectIds != null)
            {
                HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

                foreach (string id in dto.objectIds)
                {
                    if (!string.IsNullOrWhiteSpace(id) && seen.Add(id))
                        objectIds.Add(id);
                }
            }

            if (objectIds.Count == 0)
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
                    List<object> results = new(objectIds.Count);
                    List<string> notFound = [];

                    foreach (string objectId in objectIds)
                    {
                        DbInventoryItem item = ItemLock.ToggleLockedByObjectId(player, objectId);

                        if (item == null)
                        {
                            notFound.Add(objectId);
                            continue;
                        }

                        results.Add(new
                        {
                            objectId,
                            slot = item.SlotPosition,
                            name = item.Name,
                            locked = item.IsLocked
                        });
                    }

                    completionSource.SetResult(new
                    {
                        success = results.Count > 0,
                        items = results,
                        notFound
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, objectIds, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    public class ToggleItemLockDto
    {
        public List<string> objectIds
        {
            get;
            set;
        }
    }
}
