using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/lfg/remove-member", "Remove a member from an LFG posting")]
    public class RemoveMember : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override bool RequiresPlayerInGame => false;
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            RemoveMemberDto dto;
            try
            {
                dto = JsonConvert.DeserializeObject<RemoveMemberDto>(body);
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to deserialize RemoveMemberDto: {ex.Message}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid request data"
                });
                taskCompletionSource.SetResult();
                return;
            }

            if (dto == null || string.IsNullOrEmpty(dto.PostingId) || string.IsNullOrEmpty(dto.CharacterId))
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
                            error = "Posting not found"
                        });
                        taskCompletionSource.SetResult();
                        return;
                    }

                    // Verify ownership
                    if (log.IsWarnEnabled)
                        log.WarnFormat("[DBTRACE_CONTEXT] LFG remove member: FindObjectByKey<DbCoreCharacter> for posting owner. account={0} postingId={1} ownerCharacterId={2} removeCharacterId={3}", accountName, dto.PostingId, posting.DBPosting.CreatorCharacterId, dto.CharacterId);

                    var postingOwner = GameServer.Database.FindObjectByKey<DbCoreCharacter>(posting.DBPosting.CreatorCharacterId);
                    if (postingOwner == null || postingOwner.AccountName != accountName)
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "You are not the owner of this posting"
                        });
                        taskCompletionSource.SetResult();
                        return;
                    }

                    // Cannot remove self
                    if (dto.CharacterId == posting.DBPosting.CreatorCharacterId)
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "You cannot remove yourself from the group"
                        });
                        taskCompletionSource.SetResult();
                        return;
                    }

                    // Find the accepted request for this character
                    DbLfgJoinRequest targetRequest = null;
                    LFGPostingRoleDto targetRole = null;

                    foreach (var role in posting.Roles)
                    {
                        foreach (var request in role.JoinRequests)
                        {
                            if (request.CharacterId == dto.CharacterId && request.IsAccepted)
                            {
                                targetRequest = request;
                                targetRole = role;
                                break;
                            }
                        }
                        if (targetRequest != null) break;
                    }

                    if (targetRequest == null)
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "Member not found in this group"
                        });
                        taskCompletionSource.SetResult();
                        return;
                    }

                    // "Remove" the member by rejecting the request
                    targetRequest.AcceptedAt = default;
                    targetRequest.RejectedAt = DateTime.UtcNow;
                    targetRequest.Dirty = true;
                    GameServer.Database.SaveObject(targetRequest);

                    // Notify the removed player if online
                    var removedPlayer = ClientService.Instance.GetPlayerByID(dto.CharacterId);
                    if (removedPlayer != null)
                    {
                        removedPlayer.Out.SendMessage($"You have been removed from {posting.DBPosting.CreatorName}'s group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }

                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = true,
                        message = "Member removed successfully"
                    });

                    log.Info($"[API] {player.Name} removed {targetRequest.CharacterName} from posting {dto.PostingId}");
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error removing member: {ex.Message}", ex);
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

    public class RemoveMemberDto
    {
        public string PostingId { get; set; }
        public string CharacterId { get; set; }
    }
}
