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
            object response;
            try
            {
                response = LiveGroupFinderService.Instance.BuildWindow(AccountName, Player, minLevel, maxLevel);
            }
            catch (Exception ex)
            {
                log.Error($"[API] Error retrieving group window: {ex.Message}", ex);
                response = new
                {
                    success = false,
                    error = "An error occurred while retrieving group data"
                };
            }

            await c.Response.WriteAsJsonAsync(response);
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

    [APIRoute(APIMethod.POST, "/group/lfg-invite-message", "Send a live LFG candidate a tell and a group invite")]
    public class InviteGroupLfgCandidateWithMessage : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted)
                return;

            InviteGroupLfgCandidateWithMessageDto dto;
            try
            {
                using var reader = new StreamReader(c.Request.Body);
                string body = await reader.ReadToEndAsync();
                dto = string.IsNullOrWhiteSpace(body)
                    ? new InviteGroupLfgCandidateWithMessageDto()
                    : JsonConvert.DeserializeObject<InviteGroupLfgCandidateWithMessageDto>(body) ?? new InviteGroupLfgCandidateWithMessageDto();
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to deserialize InviteGroupLfgCandidateWithMessageDto: {ex.Message}");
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
                    GroupInviteResult result = LiveGroupFinderService.Instance.InviteCandidate(
                        player,
                        request.characterId,
                        request.message);

                    completionSource.SetResult(result);
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error inviting group LFG candidate with message: {ex.Message}", ex);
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

    [APIRoute(APIMethod.POST, "/group/join-request", "Ask a group leader for an invite with a tell")]
    public class RequestToJoinGroup : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted)
                return;

            RequestToJoinGroupDto dto;
            try
            {
                using var reader = new StreamReader(c.Request.Body);
                string body = await reader.ReadToEndAsync();
                dto = string.IsNullOrWhiteSpace(body)
                    ? new RequestToJoinGroupDto()
                    : JsonConvert.DeserializeObject<RequestToJoinGroupDto>(body) ?? new RequestToJoinGroupDto();
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to deserialize RequestToJoinGroupDto: {ex.Message}");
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
                    GroupJoinRequestResult result = LiveGroupFinderService.Instance.RequestToJoinGroup(
                        player,
                        request.leaderCharacterId,
                        request.message);

                    completionSource.SetResult(result);
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error sending group join request: {ex.Message}", ex);
                    completionSource.SetResult(new
                    {
                        success = false,
                        error = "An error occurred while sending the request"
                    });
                }
            }, (player: Player, request: dto, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/group/join-request/decline", "Decline a pending request to join your group")]
    public class DeclineGroupJoinRequest : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted)
                return;

            DeclineGroupJoinRequestDto dto;
            try
            {
                using var reader = new StreamReader(c.Request.Body);
                string body = await reader.ReadToEndAsync();
                dto = string.IsNullOrWhiteSpace(body)
                    ? new DeclineGroupJoinRequestDto()
                    : JsonConvert.DeserializeObject<DeclineGroupJoinRequestDto>(body) ?? new DeclineGroupJoinRequestDto();
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to deserialize DeclineGroupJoinRequestDto: {ex.Message}");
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
                    GroupJoinRequestResult result = LiveGroupFinderService.Instance.DeclineJoinRequest(
                        player,
                        request.characterId);

                    completionSource.SetResult(result);
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error declining group join request: {ex.Message}", ex);
                    completionSource.SetResult(new
                    {
                        success = false,
                        error = "An error occurred while declining the request"
                    });
                }
            }, (player: Player, request: dto, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/group/purpose", "Set the purpose shown with your live group")]
    public class SetGroupPurpose : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted)
                return;

            GroupPurposeDto dto;
            try
            {
                using var reader = new StreamReader(c.Request.Body);
                string body = await reader.ReadToEndAsync();
                dto = string.IsNullOrWhiteSpace(body)
                    ? new GroupPurposeDto()
                    : JsonConvert.DeserializeObject<GroupPurposeDto>(body) ?? new GroupPurposeDto();
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to deserialize GroupPurposeDto: {ex.Message}");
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
                    GroupWindowDto result = LiveGroupFinderService.Instance.SetGroupPurpose(
                        accountName,
                        player,
                        request.purpose);

                    completionSource.SetResult(result);
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error setting group purpose: {ex.Message}", ex);
                    completionSource.SetResult(new
                    {
                        success = false,
                        error = "An error occurred while setting the group purpose"
                    });
                }
            }, (accountName: AccountName, player: Player, request: dto, completionSource));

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

    public class InviteGroupLfgCandidateWithMessageDto
    {
        public string characterId { get; set; }
        public string message { get; set; }
    }

    public class RequestToJoinGroupDto
    {
        public string leaderCharacterId { get; set; }
        public string message { get; set; }
    }

    public class DeclineGroupJoinRequestDto
    {
        public string characterId { get; set; }
    }

    public class GroupPurposeDto
    {
        public string purpose { get; set; }
    }

    public class GroupVisibilityDto
    {
        public bool isPublic { get; set; } = true;
    }
}
