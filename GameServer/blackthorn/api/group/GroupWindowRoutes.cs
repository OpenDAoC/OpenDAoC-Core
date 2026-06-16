using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/group/window", "Get group window data")]
    public class GetGroupWindow : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted)
                return;

            GameLoopService.Instance.Post(static async state =>
            {
                var (context, accountName, player, tcs) = state;

                try
                {
                    GroupWindowDto dto = LiveGroupFinderService.Instance.BuildWindow(accountName, player);
                    await context.Response.WriteAsJsonAsync(dto);
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error retrieving group window: {ex.Message}", ex);
                    if (!context.Response.HasStarted)
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "An error occurred while retrieving group data"
                        });
                    }
                }

                tcs.SetResult();
            }, (context: c, accountName: AccountName, player: Player, tcs: taskCompletionSource));

            await taskCompletionSource.Task;
        }
    }

    [APIRoute(APIMethod.POST, "/group/lfg-flags", "Replace your active live LFG flags")]
    public class ReplaceGroupLfgFlags : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted)
                return;

            ReplaceGroupLfgFlagsDto dto;
            try
            {
                using var reader = new StreamReader(c.Request.Body);
                string body = await reader.ReadToEndAsync();
                dto = string.IsNullOrWhiteSpace(body)
                    ? new ReplaceGroupLfgFlagsDto()
                    : JsonConvert.DeserializeObject<ReplaceGroupLfgFlagsDto>(body) ?? new ReplaceGroupLfgFlagsDto();
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to deserialize ReplaceGroupLfgFlagsDto: {ex.Message}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid request data"
                });
                taskCompletionSource.SetResult();
                return;
            }

            GameLoopService.Instance.Post(static async state =>
            {
                var (context, accountName, player, request, tcs) = state;

                try
                {
                    GroupWindowDto result = LiveGroupFinderService.Instance.ReplaceFlags(
                        accountName,
                        player,
                        request.characterIds ?? new List<string>(),
                        request.note);

                    await context.Response.WriteAsJsonAsync(result);
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error replacing group LFG flags: {ex.Message}", ex);
                    if (!context.Response.HasStarted)
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "An error occurred while updating LFG flags"
                        });
                    }
                }

                tcs.SetResult();
            }, (context: c, accountName: AccountName, player: Player, request: dto, tcs: taskCompletionSource));

            await taskCompletionSource.Task;
        }
    }

    [APIRoute(APIMethod.POST, "/group/lfg-flags/remove", "Remove your active live LFG flags")]
    public class RemoveGroupLfgFlags : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted)
                return;

            RemoveGroupLfgFlagsDto dto;
            try
            {
                using var reader = new StreamReader(c.Request.Body);
                string body = await reader.ReadToEndAsync();
                dto = string.IsNullOrWhiteSpace(body)
                    ? new RemoveGroupLfgFlagsDto()
                    : JsonConvert.DeserializeObject<RemoveGroupLfgFlagsDto>(body) ?? new RemoveGroupLfgFlagsDto();
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to deserialize RemoveGroupLfgFlagsDto: {ex.Message}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid request data"
                });
                taskCompletionSource.SetResult();
                return;
            }

            GameLoopService.Instance.Post(static async state =>
            {
                var (context, accountName, player, request, tcs) = state;

                try
                {
                    GroupWindowDto result = LiveGroupFinderService.Instance.RemoveFlags(
                        accountName,
                        player,
                        request.characterIds ?? new List<string>());

                    await context.Response.WriteAsJsonAsync(result);
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error removing group LFG flags: {ex.Message}", ex);
                    if (!context.Response.HasStarted)
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "An error occurred while removing LFG flags"
                        });
                    }
                }

                tcs.SetResult();
            }, (context: c, accountName: AccountName, player: Player, request: dto, tcs: taskCompletionSource));

            await taskCompletionSource.Task;
        }
    }

    public class ReplaceGroupLfgFlagsDto
    {
        public List<string> characterIds { get; set; } = new List<string>();
        public string note { get; set; }
    }

    public class RemoveGroupLfgFlagsDto
    {
        public List<string> characterIds { get; set; } = new List<string>();
    }
}
