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

            int? minLevel = ReadLevelQuery(c, "minLevel");
            int? maxLevel = ReadLevelQuery(c, "maxLevel");
            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, player, minLevel, maxLevel, completionSource) = state;

                try
                {
                    GroupWindowDto dto = LiveGroupFinderService.Instance.BuildWindow(accountName, player, minLevel, maxLevel);
                    completionSource.SetResult(dto);
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error retrieving group window: {ex.Message}", ex);
                    completionSource.SetResult(new
                    {
                        success = false,
                        error = "An error occurred while retrieving group data"
                    });
                }
            }, (accountName: AccountName, player: Player, minLevel, maxLevel, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }

        private static int? ReadLevelQuery(HttpContext c, string key)
        {
            string value = c.Request.Query[key];
            if (!int.TryParse(value, out int parsed))
                return null;

            return Math.Max(1, Math.Min(50, parsed));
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

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, player, request, completionSource) = state;

                try
                {
                    GroupWindowDto result = LiveGroupFinderService.Instance.ReplaceFlags(
                        accountName,
                        player,
                        request.characterIds ?? new List<string>(),
                        request.notesByCharacterId ?? new Dictionary<string, string>(),
                        request.note);

                    completionSource.SetResult(result);
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error replacing group LFG flags: {ex.Message}", ex);
                    completionSource.SetResult(new
                    {
                        success = false,
                        error = "An error occurred while updating LFG flags"
                    });
                }
            }, (accountName: AccountName, player: Player, request: dto, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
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

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, player, request, completionSource) = state;

                try
                {
                    GroupWindowDto result = LiveGroupFinderService.Instance.RemoveFlags(
                        accountName,
                        player,
                        request.characterIds ?? new List<string>());

                    completionSource.SetResult(result);
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error removing group LFG flags: {ex.Message}", ex);
                    completionSource.SetResult(new
                    {
                        success = false,
                        error = "An error occurred while removing LFG flags"
                    });
                }
            }, (accountName: AccountName, player: Player, request: dto, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/group/lfg-invite", "Invite a live LFG candidate to your group")]
    public class InviteGroupLfgCandidate : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted)
                return;

            InviteGroupLfgCandidateDto dto;
            try
            {
                using var reader = new StreamReader(c.Request.Body);
                string body = await reader.ReadToEndAsync();
                dto = string.IsNullOrWhiteSpace(body)
                    ? new InviteGroupLfgCandidateDto()
                    : JsonConvert.DeserializeObject<InviteGroupLfgCandidateDto>(body) ?? new InviteGroupLfgCandidateDto();
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to deserialize InviteGroupLfgCandidateDto: {ex.Message}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid request data"
                });
                taskCompletionSource.SetResult();
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, request, completionSource) = state;

                try
                {
                    GroupInviteResult result = LiveGroupFinderService.Instance.InviteCandidate(player, request.characterId);
                    completionSource.SetResult(result);
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error inviting group LFG candidate: {ex.Message}", ex);
                    completionSource.SetResult(new
                    {
                        success = false,
                        error = "An error occurred while sending the invite"
                    });
                }
            }, (player: Player, request: dto, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/group/visibility", "Set whether your live group is visible to LFG players")]
    public class SetGroupVisibility : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted)
                return;

            using var reader = new StreamReader(c.Request.Body);
            GroupVisibilityDto dto = JsonConvert.DeserializeObject<GroupVisibilityDto>(await reader.ReadToEndAsync()) ?? new GroupVisibilityDto();
            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, player, isPublic, completionSource) = state;
                completionSource.SetResult(LiveGroupFinderService.Instance.SetGroupVisibility(accountName, player, isPublic));
            }, (accountName: AccountName, player: Player, isPublic: dto.isPublic, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    public class ReplaceGroupLfgFlagsDto
    {
        public List<string> characterIds { get; set; } = new List<string>();
        public Dictionary<string, string> notesByCharacterId { get; set; } = new Dictionary<string, string>();
        public string note { get; set; }
    }

    public class RemoveGroupLfgFlagsDto
    {
        public List<string> characterIds { get; set; } = new List<string>();
    }

    public class InviteGroupLfgCandidateDto
    {
        public string characterId { get; set; }
    }

    public class GroupVisibilityDto
    {
        public bool isPublic { get; set; } = true;
    }
}
