using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/lfg/accepted-postings", "Get LFG postings where the player has been accepted", runOnGameLoop: true)]
    public class GetAcceptedPostings : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
            {
                taskCompletionSource.SetResult();
                return;
            }

            GameLoopService.Instance.Post(static async state =>
            {
            var (context, player, AccountName, taskCompletionSource) = state;

            try
            {
                // Get all postings for the player's realm
                var allPostings = LFGPostingService.Instance.GetPostingsForRealm((eRealm)player.Realm);

                if (allPostings == null)
                {
                    allPostings = new List<LFGPosting>();
                }

                // Filter for postings where the user is accepted
                var acceptedPostings = new List<LFGPosting>();
                foreach (var posting in allPostings)
                {
                    bool isAccepted = false;
                    foreach (var role in posting.Roles)
                    {
                        foreach (var request in role.JoinRequests)
                        {
                            if (request.AccountName == AccountName && request.IsAccepted)
                            {
                                isAccepted = true;
                                break;
                            }
                        }
                        if (isAccepted) break;
                    }

                    if (isAccepted)
                    {
                        acceptedPostings.Add(posting);
                    }
                }

                static int eRealmToID(eRealm realm)
                {
                    switch (realm)
                    {
                        case eRealm.None: return 0;
                        case eRealm.Albion: return 1;
                        case eRealm.Midgard: return 2;
                        case eRealm.Hibernia: return 3;
                        default: return 0;
                    }
                }

                //we should cache!!
                List<DbCoreCharacter> pendingRequestCharacters = new List<DbCoreCharacter>();
                foreach (var posting in acceptedPostings)
                {
                    foreach (var role in posting.Roles)
                    {
                        foreach (var request in role.JoinRequests)
                        {
                            //  if (!request.IsPending) continue;
                            DbCoreCharacter character = GameServer.Database.FindObjectByKey<DbCoreCharacter>(request.CharacterId);
                            if (character != null)
                            {
                                pendingRequestCharacters.Add(character);
                            }
                        }
                    }
                }
                // Convert postings to API response format
                List<object> postingList = new List<object>();
                foreach (var p in acceptedPostings)
                {
                    var groupMembers = new List<object>();

                    // Add owner
                    if (!string.IsNullOrEmpty(p.DBPosting.CreatorCharacterId))
                    {
                        DbCoreCharacter ownerCharacter = GameServer.Database.FindObjectByKey<DbCoreCharacter>(p.DBPosting.CreatorCharacterId);
                        if (ownerCharacter != null)
                        {
                            groupMembers.Add(new PostingCharacterDto()
                            {
                                id = ownerCharacter.ObjectId,
                                name = ownerCharacter.Name,
                                level = ownerCharacter.Level,
                                classId = ownerCharacter.Class,
                                isMe = ownerCharacter.AccountName == AccountName
                            });
                        }
                    }

                    foreach (var role in p.Roles)
                    {
                        foreach (var request in role.JoinRequests)
                        {
                            if (!request.IsAccepted)
                            {
                                continue;
                            }
                            DbCoreCharacter character = GameServer.Database.FindObjectByKey<DbCoreCharacter>(request.CharacterId);
                            if (character == null) continue;
                            groupMembers.Add(new PostingCharacterDto()
                            {
                                id = character.ObjectId,
                                name = character.Name,
                                level = character.Level,
                                classId = character.Class,
                                isMe = character.AccountName == AccountName
                            });
                        }
                    }
                    
                        var ownsPosting = p.DBPosting.CreatorCharacterId == player?.DBCharacter?.ObjectId;
                        
                        var postingDto = new
                        {
                            isOwnPosting = ownsPosting,
                            postingId = p.DBPosting.ObjectId,
                            creatorCharacterId = p.DBPosting.CreatorCharacterId,
                            creatorName = p.DBPosting.CreatorName,
                            activityType = p.ActivityType.ToString(),
                            timeType = p.TimeType.ToString(),
                            objective = p.DBPosting.Objective,
                            neededRoles = p.Roles.Select(a => new 
                            {
                                dbRole = new
                                {
                                    id = a.DBRole.ObjectId,
                                    role = a.DBRole.Role,
                                    countNeeded = a.DBRole.CountNeeded,
                                    postingId = a.DBRole.PostingId,

                                },
                                joinRequests = a.JoinRequests.Select(b =>
                                {
                                    var character = pendingRequestCharacters.FirstOrDefault(c => c.ObjectId == b.CharacterId);
                                    return new
                                    {
                                        id = b.ObjectId,
                                        isPending = b.IsPending,
                                        character = new PostingCharacterDto()
                                        {
                                            id = character.ObjectId,
                                            name = character.Name,
                                            level = character.Level,
                                            classId = character.Class,
                                            isMe = character.AccountName == AccountName
                                        }
                                    };

                                })
                            }),
                            minLevel = p.DBPosting.MinLevel,
                            maxLevel = p.DBPosting.MaxLevel,
                            autosplitCoins = p.DBPosting.AutosplitCoins,
                            autosplitLoot = p.DBPosting.AutosplitLoot,
                            createdAt = p.DBPosting.CreatedAt,
                            expiresAt = p.DBPosting.ExpiresAt,
                            realm = p.DBPosting.Realm,
                            currentSize = p.CurrentSize, 
                            isFull = p.IsFull(),
                            isOnline = p.IsOnline(),
                            ageInMinutes = p.AgeInMinutes,
                            minutesUntilExpiration = p.MinutesUntilExpiration,
                            formattedAge = p.GetFormattedAge(),
                            ageColor = p.GetAgeColor(),
                            // Include group member info
                            groupMembers =  groupMembers
                        };
                        postingList.Add(postingDto);
                    } 

                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = true,
                        count = postingList.Count,
                        realm = (byte)player.Realm,
                        postings = postingList
                    });

                    log.Debug($"[API] Retrieved {postingList.Count} accepted LFG postings for {player.Name} ({player.Realm})");
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error retrieving accepted LFG postings: {ex.Message}", ex);
                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "An error occurred while retrieving accepted postings"
                    });
                }

                taskCompletionSource.SetResult();
            }, (context: c, Player, AccountName, taskCompletionSource));

            await taskCompletionSource.Task;
        }
    }
}
