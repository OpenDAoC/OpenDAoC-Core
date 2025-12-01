using System;
using System.IO;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/lfg/withdraw-request", "Withdraw your own LFG join request", runOnGameLoop: true)]
    public class WithdrawLfgRequest : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override bool RequiresPlayerInGame => false;
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            WithdrawLfgRequestDto dto;
            try
            {
                dto = JsonConvert.DeserializeObject<WithdrawLfgRequestDto>(body);
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to deserialize WithdrawLfgRequestDto: {ex.Message}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid request data"
                });
                taskCompletionSource.SetResult();
                return;
            }

            if (dto == null || string.IsNullOrEmpty(dto.PostingId) || string.IsNullOrEmpty(dto.requestId))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Missing posting ID or character ID"
                });
                taskCompletionSource.SetResult();
                return;
            }

            GameLoopService.Instance.Post(static async state =>
            {
                var (context, player, accountName, taskCompletionSource, dto) = state;

                try
                { 
                    // Get the posting
                    var posting = LFGPostingService.Instance.GetPostingById(dto.PostingId);
                    if (posting == null)
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "Posting not found or has expired"
                        });
                        taskCompletionSource.SetResult();
                        return;
                    }
                    DbLfgJoinRequest request = null;
                    foreach (var role in posting.Roles)
                    {
                        foreach (var rr in role.JoinRequests)
                        {
                            if (rr.IsPending && rr.AccountName == accountName && rr.ObjectId == dto.requestId)
                            {
                                request = rr;
                                break;
                            }
                        }
                    }
                    request.RejectedAt = DateTime.UtcNow;
                    GameServer.Database.SaveObject(request);
                    log.Info($"Saving request {request.ObjectId}");
 
                    // Notify the posting creator if they're online
                    var creator = posting.GetCreator();
                    if (creator?.ObjectState == GameObject.eObjectState.Active)
                    {
                        creator.Out.SendMessage($"[API]   withdrew their request for posting  group.",
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }

                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = true,
                        message = "Your request has been withdrawn"
                    });

                    log.Info($"[API]   withdrew their request for posting {dto.PostingId}"); 
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error withdrawing LFG request: {ex.Message}", ex);
                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "An error occurred while processing your request"
                    });
                }

                taskCompletionSource.SetResult();
            }, (context: c, Player, AccountName, taskCompletionSource, dto));

            await taskCompletionSource.Task;
        }
    }

    public class WithdrawLfgRequestDto
    {
        public string PostingId { get; set; }
        public string requestId { get; set; }
    }
}

