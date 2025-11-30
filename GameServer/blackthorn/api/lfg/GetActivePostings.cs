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
    [APIRoute(APIMethod.GET, "/lfg/active-postings", "Get all active LFG postings for pl ayer's realm", runOnGameLoop: true)]
    public class GetActivePostings : InGameRouteHandler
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
                var postings = LFGPostingService.Instance.GetPostingsForRealm((eRealm)player.Realm);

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
                        postings = postings.Where(p => ids.Contains(p.PostingId)).ToList();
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

                    // Add owner
                    if (!string.IsNullOrEmpty(p.CreatorCharacterId))
                    {
                        DbCoreCharacter ownerCharacter = GameServer.Database.FindObjectByKey<DbCoreCharacter>(p.CreatorCharacterId);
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
                                classId = character.Class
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
                        var ownsPosting = p.CreatorCharacterId == player?.DBCharacter?.ObjectId;
                        if (!ownsPosting)
                        {
                            //pendingRequests = pendingRequests.Where(r => r.isMe).ToList();
                        }

                        //should be changed to acc based=
                        var postingDto = new
                        {
                            isOwnPosting = ownsPosting,
                            postingId = p.PostingId,
                            creatorCharacterId = p.CreatorCharacterId,
                            creatorName = p.CreatorName,
                            activityType = p.ActivityType.ToString(),
                            groupSize = p.GroupSize.ToString(),
                            timeType = p.TimeType.ToString(),
                            objective = p.Objective,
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
                            minLevel = p.MinLevel,
                            maxLevel = p.MaxLevel,
                            autosplitCoins = p.AutosplitCoins,
                            autosplitLoot = p.AutosplitLoot,
                            createdAt = p.CreatedAt,
                            expiresAt = p.ExpiresAt,
                            realm = eRealmToID(p.Realm),
                            currentSize = p.CurrentSize,
                            maxSize = p.MaxSize,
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

                    log.Debug($"[API] Retrieved {postingList.Count} active LFG postings for {player.Name} ({player.Realm})");
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error retrieving active LFG postings: {ex.Message}", ex);
                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "An error occurred while retrieving postings"
                    });
                }

                taskCompletionSource.SetResult();
            }, (context: c, Player, AccountName, taskCompletionSource));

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
