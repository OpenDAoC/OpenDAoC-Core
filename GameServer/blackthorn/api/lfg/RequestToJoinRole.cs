using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/lfg/request-to-join-role", "Request to join a specific LFG posting role")]
    public class RequestToJoinRole : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override bool RequiresPlayerInGame => false;
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            RequestToJoinRoleDto dto;
            try
            {
                dto = JsonConvert.DeserializeObject<RequestToJoinRoleDto>(body);
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to deserialize RequestToJoinRoleDto: {ex.Message}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid request data"
                });
                taskCompletionSource.SetResult();
                return;
            }

            if (dto == null || string.IsNullOrEmpty(dto.PostingId) || string.IsNullOrEmpty(dto.RoleId) || string.IsNullOrEmpty(dto.CharacterId))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Missing posting ID, role ID, or character ID"
                });
                taskCompletionSource.SetResult();
                return;
            }

            GameLoopService.Instance.Post(static async state =>
            {
                var (context, player, accountName, taskCompletionSource, dto) = state;

                try
                {
                    // Get the character data from database
                    if (log.IsWarnEnabled)
                        log.WarnFormat("[DBTRACE_CONTEXT] LFG request to join: FindObjectByKey<DbCoreCharacter> for requesting character. account={0} postingId={1} roleId={2} characterId={3}", accountName, dto.PostingId, dto.RoleId, dto.CharacterId);

                    var character = GameServer.Database.FindObjectByKey<DbCoreCharacter>(dto.CharacterId);
                    if (character == null)
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "Character not found"
                        });
                        taskCompletionSource.SetResult();
                        return;
                    }
                    if (character.AccountName != accountName)
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "Character not found"
                        });
                        taskCompletionSource.SetResult();
                        return;
                    }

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
                    if (log.IsWarnEnabled)
                        log.WarnFormat("[DBTRACE_CONTEXT] LFG request to join: FindObjectByKey<DbCoreCharacter> for posting owner. account={0} postingId={1} characterId={2}", accountName, dto.PostingId, posting.DBPosting.CreatorCharacterId);

                    var postingOwner = GameServer.Database.FindObjectByKey<DbCoreCharacter>(posting.DBPosting.CreatorCharacterId);
                    
                    if (posting.DBPosting.CreatorCharacterId == character.ObjectId || postingOwner == null || postingOwner.AccountName == character.AccountName)
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "You cannot request to join your own posting"
                        });
                        taskCompletionSource.SetResult();
                        return;
                    }

                    foreach (var role in posting.Roles)
                    {
                        foreach (var request in role.JoinRequests)
                        {
                            if (request.AccountName == accountName && (request.IsPending || request.IsAccepted))
                            {
                                await context.Response.WriteAsJsonAsync(new
                                {
                                    success = false,
                                    error = request.IsAccepted
                                        ? $"You have already been accepted into this posting on {request.CharacterName}!"
                                        : $"You already have a pending request for this posting on {request.CharacterName}!"
                                });
                                taskCompletionSource.SetResult();
                                return;
                            }

                            if (role.DBRole.ObjectId == dto.RoleId && request.CharacterId == dto.CharacterId && request.IsPending)
                            {

                                await context.Response.WriteAsJsonAsync(new
                                {
                                    success = false,
                                    error = "You already have a pending request for this posting"
                                });
                                taskCompletionSource.SetResult();
                                return;
                            }
                        }
                    } 
                    var postingRole = posting.Roles.FirstOrDefault(A => A.DBRole?.ObjectId == dto.RoleId);
                    if (postingRole == null)
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "Role not found"
                        });
                        taskCompletionSource.SetResult();
                        return;
                    }
                 

                    // Check if anyone has already been accepted for this role
                    /*
                    var existingAcceptedRequest = GameServer.Database.SelectObjects<DbLfgJoinRequest>(
                        "PostingId = @PostingId AND PostingRoleId = @RoleId AND RejectedAt IS NULL",
                        new[] { 
                            new QueryParameter("@PostingId", dto.PostingId),
                            new QueryParameter("@RoleId", dto.RoleId)
                        });*/


                    //   var existingAcceptedRequest = GameServer.Database.SelectObjects<DbLfgJoinRequest>(DB.Column("PostingId").IsEqualTo(dto.PostingId).And(DB.Column("PostingRoleId").IsEqualTo(dto.RoleId)));

                    await postingRole.semaphore.WaitAsync();
                    try
                    {
                        int acceptedRequestsForRole = 0;
                        foreach (var rr in postingRole.JoinRequests)
                        {
                            if (rr.IsAccepted) acceptedRequestsForRole += 1;
                            if (rr.IsAccepted && rr.AccountName == accountName)
                            {
                                await context.Response.WriteAsJsonAsync(new
                                {
                                    success = false,
                                    error = $"You have already been accepted into this role on {rr.CharacterName}!"
                                });
                                taskCompletionSource.SetResult();
                                return;
                            }
                        }
                        if (acceptedRequestsForRole >= postingRole.DBRole.CountNeeded)
                        {
                            await context.Response.WriteAsJsonAsync(new
                            {
                                success = false,
                                error = $"This role does not need any more players!"
                            });
                            taskCompletionSource.SetResult();
                            return;
                        }
                        /*
                        // Parse the class IDs from the role
                        var allowedClassIds = dbRole.ClassIDs
                            .Split(';')
                            .Where(id => !string.IsNullOrWhiteSpace(id))
                            .Select(id => int.TryParse(id.Trim(), out var classId) ? classId : -1)
                            .Where(id => id >= 0)
                            .ToList();

                        // Check if player's class is allowed for this role
                        if (allowedClassIds.Count > 0 && !allowedClassIds.Contains(character.Class))
                        {
                            var classNames = allowedClassIds
                                .Select(id => ScriptMgr.FindCharacterClass(id)?.Name ?? "Unknown")
                                .ToList();

                            await context.Response.WriteAsJsonAsync(new
                            {
                                success = false,
                                error = $"Your class is not eligible for this role. Required: {string.Join(", ", classNames)}"
                            });
                            taskCompletionSource.SetResult();
                            return;
                        }*/

                        // Check level requirements
                        if (posting.DBPosting.MinLevel > 0 && character.Level < posting.DBPosting.MinLevel)
                        {
                            await context.Response.WriteAsJsonAsync(new
                            {
                                success = false,
                                error = $"Your level ({character.Level}) is below the minimum requirement ({posting.DBPosting.MinLevel})"
                            });
                            taskCompletionSource.SetResult();
                            return;
                        }

                        if (posting.DBPosting.MaxLevel > 0 && character.Level > posting.DBPosting.MaxLevel)
                        {
                            await context.Response.WriteAsJsonAsync(new
                            {
                                success = false,
                                error = $"Your level ({character.Level}) is above the maximum requirement ({posting.DBPosting.MaxLevel})"
                            });
                            taskCompletionSource.SetResult();
                            return;
                        }

                        // Check if posting is full
                        if (posting.IsFull())
                        {
                            await context.Response.WriteAsJsonAsync(new
                            {
                                success = false,
                                error = "This group is already full"
                            });
                            taskCompletionSource.SetResult();
                            return;
                        }

                        // Create the join request with role assignment
                        /*
                        var request = new PendingJoinRequest
                        {
                            RequestorCharacterId = character.ObjectId,
                            RequestorName = character.Name,
                            RequestedAt = DateTime.Now,
                            ExpiresAt = DateTime.Now.AddMinutes(5),
                            Role = dbRole
                        };
                        */

                        var request = new DbLfgJoinRequest()
                        {
                            ObjectId = System.Guid.NewGuid().ToString(),
                            PostingId = posting.DBPosting.ObjectId,
                            CharacterId = character.ObjectId,
                            CharacterName = character.Name,
                            AccountName = character.AccountName,
                            PostingRoleId = postingRole.DBRole.ObjectId,
                            CreatedAt = DateTime.UtcNow,
                            Dirty = true
                        };
                        var isOpenInstantJoin = string.Equals(posting.DBPosting.GroupingMode, "open", StringComparison.OrdinalIgnoreCase);
                        if (isOpenInstantJoin)
                        {
                            request.AcceptedAt = DateTime.UtcNow;
                        }
                        GameServer.Database.AddObject(request); 


                        /*
                        // Notify the posting creator if they're online
                        var creator = posting.GetCreator();
                        if (creator?.ObjectState == GameObject.eObjectState.Active)
                        {
                            var charClass = ScriptMgr.FindCharacterClass(character.Class);
                            var className = charClass?.Name ?? "Unknown";

                            creator.Out.SendCustomDialog(
                                $"{character.Name} (L{character.Level} {className} RR{character.RealmLevel}) requests to join your {posting.ActivityType} group for a specific role.",
                                (p, response) =>
                                {
                                    if (response == 0x01) // Accept
                                        LFGPostingService.Instance.AcceptJoinRequest(p, posting, request.ObjectId);
                                    else // Deny
                                        LFGPostingService.Instance.DenyJoinRequest(p, posting, request.ObjectId);
                                });
                        }*/
                        postingRole.JoinRequests.Add(request);

                        if (isOpenInstantJoin)
                        {
                            NotifyInstantJoin(posting, character, postingRole);
                        }
                        else
                        {
                            NotifyLeaderOfJoinRequest(posting, character, postingRole);
                        }

                        // Send success response
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = true,
                            message = isOpenInstantJoin
                                ? "You have joined this LFG posting"
                                : "Your request has been sent to the group leader",
                            request = new
                            {
                                postingId = dto.PostingId,
                                roleId = dto.RoleId,
                                requestedAt = request.CreatedAt,
                                isAccepted = request.IsAccepted
                            }
                        });

                        log.Info(isOpenInstantJoin
                            ? $"[API] {character.Name} instantly joined posting {dto.PostingId} for role {dto.RoleId}"
                            : $"[API] {character.Name} requested to join posting {dto.PostingId} for role {dto.RoleId}");
                    }
                    finally
                    {
                        postingRole.semaphore.Release();
                    }

                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error requesting to join role: {ex.Message}", ex);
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

        static void NotifyLeaderOfJoinRequest(LFGPosting posting, DbCoreCharacter requestor, LFGPostingRoleDto role)
        {
            try
            {
                var leaderCharacter = GameServer.Database.FindObjectByKey<DbCoreCharacter>(posting.DBPosting.CreatorCharacterId);
                if (leaderCharacter == null) return;

                string message = $"[LFG] {requestor.Name} (L{requestor.Level}) has requested to join your group for the {role.DBRole.Role} role.";

                // 1) In-game message
                var leaderPlayer = ClientService.Instance.GetClientFromAccountName(leaderCharacter.AccountName)?.Player;

                if (leaderPlayer != null)
                {
                    leaderPlayer.Out.SendMessage(message, PacketHandler.eChatType.CT_System, PacketHandler.eChatLoc.CL_SystemWindow);
                }
                else
                {
                    // Queue offline message
                    var notification = new DBPendingIngameMessage
                    {
                        ObjectId = Guid.NewGuid().ToString(),
                        OwnerID = leaderCharacter.ObjectId,
                        Category = "lfg_request",
                        Message = message,
                        CreatedAt = DateTime.UtcNow,
                        Dirty = true
                    };
                    GameServer.Database.AddObject(notification);
                }

                // 2) Discord DM
                var accountSettings = GameServer.Database.FindObjectByKey<DBAccountSettings>(leaderCharacter.AccountName);
                if (accountSettings != null && !string.IsNullOrEmpty(accountSettings.DiscordID))
                {
                    _ = Task.Run(async () =>
                    {
                        await DiscordGatewayService.SendDirectMessage(accountSettings.DiscordID, message);
                    });
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error notifying leader of join request: {ex.Message}", ex);
            }
        }

        static void NotifyInstantJoin(LFGPosting posting, DbCoreCharacter requestor, LFGPostingRoleDto role)
        {
            try
            {
                var creator = posting.GetCreator();
                var requestorPlayer = ClientService.Instance.GetPlayerByID(requestor.ObjectId);

                if (creator?.ObjectState == GameObject.eObjectState.Active && requestorPlayer?.ObjectState == GameObject.eObjectState.Active)
                {
                    creator.Out.SendGroupInviteCommand(requestorPlayer, $"{creator.Name} invites you to join their group.");
                    requestorPlayer.Out.SendMessage($"You have joined {creator.Name}'s LFG posting.", PacketHandler.eChatType.CT_System, PacketHandler.eChatLoc.CL_SystemWindow);
                    creator.Out.SendMessage($"[LFG] {requestor.Name} joined your group for the {role.DBRole.Role} role.", PacketHandler.eChatType.CT_System, PacketHandler.eChatLoc.CL_SystemWindow);
                    return;
                }

                if (requestorPlayer?.ObjectState == GameObject.eObjectState.Active)
                {
                    requestorPlayer.Out.SendMessage($"You have joined {posting.DBPosting.CreatorName}'s LFG posting.", PacketHandler.eChatType.CT_System, PacketHandler.eChatLoc.CL_SystemWindow);
                }
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to notify instant LFG join: {ex.Message}", ex);
            }
        }
    }

    public class RequestToJoinRoleDto
    {
        public string PostingId { get; set; }
        public string RoleId { get; set; }
        public string CharacterId { get; set; }
    }
}

