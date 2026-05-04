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
    internal static class LfgPostingApiMapper
    {
        internal static string BuildGroupSizeLabel(LFGPosting posting)
        {
            if (posting == null)
            {
                return "Group";
            }

            if ((eLFGGroupType)posting.DBPosting.GroupType == eLFGGroupType.RealmGathering)
            {
                return "Realm Gathering";
            }

            if ((eLFGGroupType)posting.DBPosting.GroupType == eLFGGroupType.ServerGathering)
            {
                return "Server Gathering";
            }

            if ((eLFGGroupType)posting.DBPosting.GroupType == eLFGGroupType.Raid)
            {
                return "Raid";
            }

            var neededCount = posting.Roles?.Sum(role => role.DBRole?.CountNeeded ?? 0) ?? 0;
            var totalPartySize = Math.Max(1, neededCount + 1);

            if (totalPartySize >= 8)
            {
                return "8-Man";
            }

            if (totalPartySize >= 6)
            {
                return "Full Group";
            }

            if (totalPartySize >= 4)
            {
                return "XP Group";
            }

            return totalPartySize <= 1 ? "Solo" : "Small Group";
        }

        internal static int CountPendingRequests(LFGPosting posting)
        {
            return posting?.Roles?.Sum(role => role.JoinRequests.Count(request => request.IsPending)) ?? 0;
        }
    }

    [APIRoute(APIMethod.GET, "/lfg/active-postings", "Get all active LFG postings for pl ayer's realm")]
    public class GetActivePostings : InGameRouteHandler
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
            if (c.Response.HasStarted)
            {
                return;
            }

            GameLoopService.Instance.Post(static async state =>
            {
            var (context, accountName, taskCompletionSource) = state;

            try
            {
                    // Get all postings for the player's realm
                var postings = LFGPostingService.Instance.GetAllPostings();

                if (postings == null)
                {
                    postings = new List<LFGPosting>();
                }

                // Check for 'ids' query parameter
                if (context.Request.Query.ContainsKey("ids"))
                {
                    var idsParam = context.Request.Query["ids"].ToString();
                    if (!string.IsNullOrEmpty(idsParam))
                    {
                        var ids = idsParam.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                        postings = postings.Where(p => ids.Contains(p.DBPosting.ObjectId)).ToList();
                    }
                } 

                //we should cache!!
                List<DbCoreCharacter> pendingRequestCharacters = new List<DbCoreCharacter>();
                if (log.IsWarnEnabled)
                    log.WarnFormat("[DBTRACE_CONTEXT] LFG active postings: resolving pending request characters via FindObjectByKey<DbCoreCharacter>. account={0} postings={1}", accountName, postings.Count);

                foreach (var posting in postings)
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
                foreach (var p in postings)
                {
                    /*
                     *   groupMembers = p.GetOnlineGroupMembers().Select(gm => new
                        {
                            name = gm.Name,
                            level = gm.Level,
                            className = gm.CharacterClass?.Name ?? "Unknown",
                            realmLevel = gm.RealmLevel
                        })#
                    */
                    var groupMembers = new List<object>();
                    DbCoreCharacter ownerCharacter = null;
                    // Add owner
                    if (!string.IsNullOrEmpty(p.DBPosting.CreatorCharacterId))
                    {
                        if (log.IsWarnEnabled)
                            log.WarnFormat("[DBTRACE_CONTEXT] LFG active postings: resolving owner character via FindObjectByKey<DbCoreCharacter>. account={0} postingId={1} characterId={2}", accountName, p.DBPosting.ObjectId, p.DBPosting.CreatorCharacterId);

                        ownerCharacter = GameServer.Database.FindObjectByKey<DbCoreCharacter>(p.DBPosting.CreatorCharacterId);
                        if (ownerCharacter != null)
                        {
                            groupMembers.Add(new PostingCharacterDto()
                            {
                                id = ownerCharacter.ObjectId,
                                name = ownerCharacter.Name,
                                level = ownerCharacter.Level,
                                classId = ownerCharacter.Class,
                                isMe = ownerCharacter.AccountName == accountName,
                                realm = ownerCharacter.Realm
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
                            if (log.IsWarnEnabled)
                                log.WarnFormat("[DBTRACE_CONTEXT] LFG active postings: resolving accepted request character via FindObjectByKey<DbCoreCharacter>. account={0} postingId={1} characterId={2}", accountName, p.DBPosting.ObjectId, request.CharacterId);

                            DbCoreCharacter character = GameServer.Database.FindObjectByKey<DbCoreCharacter>(request.CharacterId);
                            if (character == null) continue;
                            groupMembers.Add(new PostingCharacterDto()
                            {
                                id = character.ObjectId,
                                name = character.Name,
                                level = character.Level,
                                classId = character.Class
                                ,
                                realm = character.Realm
                            });
                        }
                    }
                        /*
                            var pendingRequests = p.PendingRequests.Select(a =>
                            {
                                var character = pendingRequestCharacters.FirstOrDefault(c => c.ObjectId == a.Value.CharacterId);
                                var role = p.Roles.FirstOrDefault(b => b.DBRole?.Id == a.Value.PostingRoleId);
                                return new PostingRequestDto()
                                {
                                    id = a.Value.Id,
                                    isMe = player?.Client.Account.Name == a.Value.AccountName,
                                    role = role?.DBRole?.Role,
                                    character = new PostingCharacterDto()
                                    {
                                        id = character.ObjectId,
                                        name = character.Name,
                                        level = character.Level,
                                        classId = character.Class,
                                        isMe = character.AccountName == AccountName
                                    }
                                };
                            }).ToList();*/
                        var ownsPosting = ownerCharacter?.AccountName == accountName;
                        if (!ownsPosting)
                        {
                            //pendingRequests = pendingRequests.Where(r => r.isMe).ToList();
                        }

                        //should be changed to acc based=
                        var postingDto = new
                        {
                            isOwnPosting = ownsPosting,
                            postingId = p.DBPosting.ObjectId,
                            creatorCharacterId = p.DBPosting.CreatorCharacterId,
                            creatorName = p.DBPosting.CreatorName,
                            activityType = p.ActivityType.ToString(),
                            groupSize = LfgPostingApiMapper.BuildGroupSizeLabel(p),
                            timeType = p.TimeType.ToString(),
                            objective = p.DBPosting.Objective,
                            neededRoles = p.Roles.Select(a => new //migth be allocation issue? No idea tbh, shouldn't be getting called that often.. a few times a minute? could also cache..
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
                                    if (character == null)
                                    {
                                        return new
                                        {
                                            id = b.ObjectId,
                                            isPending = b.IsPending,
                                            isAccepted = b.IsAccepted,
                                            character = new PostingCharacterDto()
                                            {
                                                id = b.CharacterId,
                                            name = "Deleted",
                                            level = 1,
                                            classId =1,
                                            isMe = false,
                                            realm = 0
                                            }
                                        };

                                    }
                                    return new
                                    {
                                        id = b.ObjectId,
                                        isPending = b.IsPending,
                                        isAccepted = b.IsAccepted,
                                        character = new PostingCharacterDto()
                                        {
                                            id = character.ObjectId,
                                            name = character.Name,
                                            level = character.Level,
                                            classId = character.Class,
                                            isMe = character.AccountName == accountName,
                                            realm = character.Realm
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
                            startTime = p.DBPosting.StartTime,
                            realm =  p.DBPosting.Realm,
                            currentSize = p.CurrentSize, 
                            isFull = p.IsFull(),
                            isOnline = p.IsOnline(),
                            ageInMinutes = p.AgeInMinutes,
                            minutesUntilExpiration = p.MinutesUntilExpiration,
                            formattedAge = p.GetFormattedAge(),
                            formattedTimeUntil = p.GetFormattedTimeUntil(),
                            ageColor = p.GetAgeColor(),
                            pendingRequestCount = LfgPostingApiMapper.CountPendingRequests(p),
                            externalCode = p.DBPosting.ExternalCode,
                            // Include group member info
                            groupMembers =  groupMembers
                        };
                        postingList.Add(postingDto);
                    } 

                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = true,
                        count = postingList.Count,
                        //realm = (byte)player.Realm,
                        postings = postingList
                    });

                    log.Debug($"[API] Retrieved {postingList.Count} active LFG postings  ");
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error retrieving active LFG postings: {ex.Message}", ex);
                    if (!context.Response.HasStarted)
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "An error occurred while retrieving postings"
                        });
                    }
                }

                taskCompletionSource.SetResult();
            }, (context: c, AccountName, taskCompletionSource));

            await taskCompletionSource.Task;
        }
    }

    public class PostingCharacterDto
    {
        public string id {
            get;
            set;
        }
        public string name
        {
            get;
            set;
        }
        public int level
        {
            get;
            set;
        }
        public int classId
        {
            get;
            set;
        }
        public bool isMe
        {
            get;
            set;
        }
        public int realm
        {
            get;
            set;
        }
    }
    /*
     *  isMe = player?.Client.Account.Name == a.Value.AccountName,
                                role = role?.DBRole?.Role,
                                character = new PostingCharacterDto()
                                {
                                    id = character.ObjectId,
                                    name = character.Name,
                                    level = character.Level,
                                    classId = character.Class,
                                    isMe = character.AccountName == AccountName
                                }
    */
    public class PostingRequestDto
    {
        public string id
        {
            get;
            set;
        }
        public bool isMe
        {
            get;
            set;
        }
        public string role
        {
            get;
            set;
        }
        public PostingCharacterDto character
        {
            get;
            set;
        }
    }
}
