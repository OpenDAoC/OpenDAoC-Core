using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/lfg/manage-request", "Accept or reject LFG join requests for your posting")]
    public class ManageLfgRequest : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override bool RequiresPlayerInGame => false;
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            ManageLfgRequestDto dto;
            try
            {
                dto = JsonConvert.DeserializeObject<ManageLfgRequestDto>(body);
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to deserialize ManageLfgRequestDto: {ex.Message}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid request data"
                });
                taskCompletionSource.SetResult();
                return;
            }

            if (dto == null || string.IsNullOrEmpty(dto.PostingId) || string.IsNullOrEmpty(dto.requestId) || 
                 string.IsNullOrEmpty(dto.Action))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Missing required fields"
                });
                taskCompletionSource.SetResult();
                return;
            }

            if (dto.Action != "accept" && dto.Action != "reject")
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Action must be 'accept' or 'reject'"
                });
                taskCompletionSource.SetResult();
                return;
            }

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, accountName, responseCompletionSource, dto) = state;

                try
                {  
                    // Get the posting
                    var posting = LFGPostingService.Instance.GetPostingById(dto.PostingId);
                    if (posting == null)
                    {
                        responseCompletionSource.SetResult(new
                        {
                            success = false,
                            error = "Posting not found or has expired"
                        });
                        return;
                    }
                     


                    if (log.IsWarnEnabled)
                        log.WarnFormat("[DBTRACE_CONTEXT] LFG manage request: FindObjectByKey<DbCoreCharacter> for posting creator. account={0} postingId={1} creatorCharacterId={2} requestId={3} action={4}", accountName, dto.PostingId, posting.DBPosting.CreatorCharacterId, dto.requestId, dto.Action);

                    var creatorCharacter = GameServer.Database.FindObjectByKey<DbCoreCharacter>(posting.DBPosting.CreatorCharacterId);
 

                    // Verify character is the creator of the posting
                    if (creatorCharacter == null || creatorCharacter.AccountName != accountName)
                    {
                        responseCompletionSource.SetResult(new
                        {
                            success = false,
                            error = "You are not the owner of this posting"
                        });
                        return;
                    }
                    DbLfgJoinRequest request = null;
                    foreach (var role in posting.Roles)
                    {
                        foreach (var rr in role.JoinRequests)
                        {
                            if (rr.ObjectId == dto.requestId) request = rr;
                        }
                    }
                    if (request == null)
                    {
                        responseCompletionSource.SetResult(new
                        {
                            success = false,
                            error = "Request not found"
                        });
                        return;
                    } 

                    // Perform the action
                    if (dto.Action == "accept")
                    { 

                        // Get requestor player if online
                        var requestor = request.GetRequestor();
                        var startsIn = posting.DBPosting.StartTime - DateTime.UtcNow;
                        var isFutureReservation = startsIn.TotalMinutes > 10;

                        // Send group invite if both players are online
                        var creator = posting.GetCreator();
                        if (!isFutureReservation &&
                            creator?.ObjectState == GameObject.eObjectState.Active &&
                            requestor?.ObjectState == GameObject.eObjectState.Active)
                        {
                            creator.Out.SendGroupInviteCommand(requestor, $"{creator.Name} invites you to join their group.");
                            requestor.Out.SendMessage($"You have been invited to join {creator.Name}'s group!",
                                eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                        else if (requestor?.ObjectState == GameObject.eObjectState.Active)
                        {
                            requestor.Out.SendMessage(
                                $"[LFG] {posting.DBPosting.CreatorName} accepted your reservation for {posting.DBPosting.Objective}. It starts at {posting.DBPosting.StartTime.ToLocalTime():HH:mm}; you will be reminded before it begins.",
                                eChatType.CT_LookingForGroup,
                                eChatLoc.CL_ChatWindow);
                        }
                         
                        request.AcceptedAt = DateTime.UtcNow;
                        GameServer.Database.SaveObject(request);

                        foreach (var role in posting.Roles)
                        {
                            foreach (var otherRequest in  role.JoinRequests)
                            {
                                if (!otherRequest.IsPending) continue;
                                Console.WriteLine($"otherREquest pending! {otherRequest.CharacterName}");
                                if (otherRequest.AccountName == request.AccountName)
                                {
                                    //Cancel other pending requests for this posting, as a human can.. only be in one place at a time!

                                    otherRequest.RejectedAt = DateTime.UtcNow;
                                    GameServer.Database.SaveObject(otherRequest);
                                }
                            }
                        }

                        LFGPostingService.Instance.RebuildPostingSnapshots();

                        responseCompletionSource.SetResult(new
                        {
                            success = true,
                            message = isFutureReservation
                                ? $"Reserved a slot for {request.CharacterName}"
                                : $"Accepted {requestor?.Name ?? request.CharacterName}'s request",
                            action = "accepted"
                        });

                        log.Info($"[API] {accountName} accepted {request.CharacterName}'s request for posting {dto.PostingId}");
                    }
                    else // reject
                    {

                        // Notify requestor if online
                        var requestor = request.GetRequestor();
                        if (requestor?.ObjectState == GameObject.eObjectState.Active)
                        {
                            requestor.Out.SendMessage($"{posting.DBPosting.CreatorName} is looking for different classes right now. Keep searching!",
                                eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }

                        request.RejectedAt = DateTime.UtcNow;
                        GameServer.Database.SaveObject(request);
                        LFGPostingService.Instance.RebuildPostingSnapshots();
                        responseCompletionSource.SetResult(new
                        {
                            success = true,
                            message = $"Rejected {requestor?.Name}'s request",
                            action = "rejected"
                        });

                        log.Info($"[API] {posting.DBPosting.CreatorName} rejected {requestor?.Name}'s request for posting {dto.PostingId}");
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error managing LFG request: {ex.Message}", ex);
                    responseCompletionSource.SetResult(new
                    {
                        success = false,
                        error = "An error occurred while processing your request"
                    });
                }

            }, (Player, AccountName, responseCompletionSource, dto));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
            await taskCompletionSource.Task;
        }
    }

    public class ManageLfgRequestDto
    {
        public string PostingId { get; set; }
        public string requestId { get; set; }
        public string Action { get; set; } // "accept" or "reject"
    }
}

