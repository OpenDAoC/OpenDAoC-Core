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
    [APIRoute(APIMethod.GET, "/lfg/accepted-postings", "Get LFG postings where the player has been accepted")]
    public class GetAcceptedPostings : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override bool RequiresPlayerInGame
        {
            get
            {
                return false;
            }
        }
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource); 

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
            var (accountName, responseCompletionSource) = state;

            try
            {
                // Get all postings for the player's realm
                var allPostings = LFGPostingService.Instance.GetAllPostings();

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
                            if (request.AccountName == accountName && request.IsAccepted)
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

                Dictionary<string, DbCoreCharacter> charactersById = LfgPostingApiMapper.LoadCharactersById(acceptedPostings);
                if (log.IsWarnEnabled)
                    log.WarnFormat("[DBTRACE_CONTEXT] LFG accepted postings: resolved characters via batched SelectObjects<DbCoreCharacter>. account={0} postings={1} characters={2}", accountName, acceptedPostings.Count, charactersById.Count);

                // Convert postings to API response format
                List<object> postingList = new List<object>();
                foreach (var p in acceptedPostings)
                {
                    var groupMembers = new List<object>();
                    DbCoreCharacter ownerCharacter = null;
                    // Add owner
                    if (!string.IsNullOrEmpty(p.DBPosting.CreatorCharacterId))
                    {
                        charactersById.TryGetValue(p.DBPosting.CreatorCharacterId, out ownerCharacter);
                        if (ownerCharacter != null)
                        {
                            groupMembers.Add(new PostingCharacterDto()
                            {
                                id = ownerCharacter.ObjectId,
                                name = ownerCharacter.Name,
                                level = ownerCharacter.Level,
                                classId = ownerCharacter.Class,
                                isMe = ownerCharacter.AccountName == accountName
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
                            charactersById.TryGetValue(request.CharacterId, out DbCoreCharacter character);
                            if (character == null) continue;
                            groupMembers.Add(new PostingCharacterDto()
                            {
                                id = character.ObjectId,
                                name = character.Name,
                                level = character.Level,
                                classId = character.Class,
                                isMe = character.AccountName == accountName
                            });
                        }
                    }

                    var ownsPosting = ownerCharacter?.AccountName == accountName;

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
                                charactersById.TryGetValue(b.CharacterId, out DbCoreCharacter character);
                                if (character == null)
                                {
                                    return new
                                    {
                                        id = b.ObjectId,
                                        isPending = b.IsPending,
                                        character = LfgPostingApiMapper.CreateDeletedCharacterDto(b.CharacterId)
                                    };
                                }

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
                                        isMe = character.AccountName == accountName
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

                responseCompletionSource.SetResult(new
                {
                    success = true,
                    count = postingList.Count,
                    postings = postingList
                });

                log.Debug($"[API] Retrieved {postingList.Count} accepted LFG postings ");
            }
            catch (Exception ex)
            {
                log.Error($"[API] Error retrieving accepted LFG postings: {ex.Message}", ex);
                responseCompletionSource.SetResult(new
                {
                    success = false,
                    error = "An error occurred while retrieving accepted postings"
                });
            }

            }, (AccountName, responseCompletionSource));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
            await taskCompletionSource.Task;
        }
    }
}
