using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/internal/lfg-postings", "internal lfg postings")]
    public class InternalLfgPostingsRouteHandler : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (c.Request.Headers["BTAPI_KEY"] != ServerProperties.Properties.BTAPI_KEY)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false
                });
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            dynamic request = string.IsNullOrWhiteSpace(body)
                ? new ExpandoObject()
                : JsonConvert.DeserializeObject<ExpandoObject>(body);

            string[] ids = Array.Empty<string>();
            if (request is IDictionary<string, object> values && values.TryGetValue("ids", out var idsValue) && idsValue is IEnumerable<object> idsEnumerable)
            {
                ids = idsEnumerable
                    .Select(value => value?.ToString())
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .ToArray();
            }

            bool upcomingOnly = false;
            if (request is IDictionary<string, object> upcomingValues && upcomingValues.TryGetValue("upcomingOnly", out var upcomingValue))
            {
                bool.TryParse(upcomingValue?.ToString(), out upcomingOnly);
            }

            int? limit = null;
            if (request is IDictionary<string, object> limitValues && limitValues.TryGetValue("limit", out var limitValue) && int.TryParse(limitValue?.ToString(), out int parsedLimit) && parsedLimit > 0)
            {
                limit = parsedLimit;
            }

            GameLoopService.Instance.Post(static async state =>
            {
                var (context, taskCompletionSource, ids, upcomingOnly, limit) = state;

                try
                {
                    List<LFGPosting> postings = LFGPostingService.Instance.GetAllPostings() ?? new List<LFGPosting>();

                    if (ids.Length > 0)
                    {
                        HashSet<string> idSet = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
                        postings = postings.Where(posting => idSet.Contains(posting.DBPosting.ObjectId)).ToList();
                    }

                    if (upcomingOnly)
                    {
                        postings = postings
                            .Where(posting => posting.DBPosting.StartTime > DateTime.UtcNow)
                            .OrderBy(posting => posting.DBPosting.StartTime)
                            .ThenByDescending(posting => posting.DBPosting.CreatedAt)
                            .ToList();
                    }
                    else
                    {
                        postings = postings
                            .OrderByDescending(posting => posting.DBPosting.CreatedAt)
                            .ToList();
                    }

                    if (limit.HasValue)
                    {
                        postings = postings.Take(limit.Value).ToList();
                    }

                    List<DbCoreCharacter> requestCharacters = new List<DbCoreCharacter>();
                    foreach (LFGPosting posting in postings)
                    {
                        foreach (LFGPostingRoleDto role in posting.Roles)
                        {
                            foreach (DbLfgJoinRequest joinRequest in role.JoinRequests)
                            {
                                if (log.IsWarnEnabled)
                                    log.WarnFormat("[DBTRACE_CONTEXT] Internal LFG postings: FindObjectByKey<DbCoreCharacter> for join request character. postingId={0} characterId={1}", posting.DBPosting.ObjectId, joinRequest.CharacterId);

                                DbCoreCharacter character = GameServer.Database.FindObjectByKey<DbCoreCharacter>(joinRequest.CharacterId);
                                if (character != null)
                                {
                                    requestCharacters.Add(character);
                                }
                            }
                        }
                    }

                    List<object> postingList = new List<object>();
                    foreach (LFGPosting posting in postings)
                    {
                        var groupMembers = new List<object>();
                        DbCoreCharacter ownerCharacter = null;
                        if (!string.IsNullOrEmpty(posting.DBPosting.CreatorCharacterId))
                        {
                            if (log.IsWarnEnabled)
                                log.WarnFormat("[DBTRACE_CONTEXT] Internal LFG postings: FindObjectByKey<DbCoreCharacter> for posting owner. postingId={0} characterId={1}", posting.DBPosting.ObjectId, posting.DBPosting.CreatorCharacterId);

                            ownerCharacter = GameServer.Database.FindObjectByKey<DbCoreCharacter>(posting.DBPosting.CreatorCharacterId);
                            if (ownerCharacter != null)
                            {
                                groupMembers.Add(new PostingCharacterDto
                                {
                                    id = ownerCharacter.ObjectId,
                                    name = ownerCharacter.Name,
                                    level = ownerCharacter.Level,
                                    classId = ownerCharacter.Class,
                                    isMe = false,
                                    realm = ownerCharacter.Realm
                                });
                            }
                        }

                        foreach (LFGPostingRoleDto role in posting.Roles)
                        {
                            foreach (DbLfgJoinRequest joinRequest in role.JoinRequests)
                            {
                                if (!joinRequest.IsAccepted)
                                {
                                    continue;
                                }

                                if (log.IsWarnEnabled)
                                    log.WarnFormat("[DBTRACE_CONTEXT] Internal LFG postings: FindObjectByKey<DbCoreCharacter> for accepted join request character. postingId={0} characterId={1}", posting.DBPosting.ObjectId, joinRequest.CharacterId);

                                DbCoreCharacter character = GameServer.Database.FindObjectByKey<DbCoreCharacter>(joinRequest.CharacterId);
                                if (character == null)
                                {
                                    continue;
                                }

                                groupMembers.Add(new PostingCharacterDto
                                {
                                    id = character.ObjectId,
                                    name = character.Name,
                                    level = character.Level,
                                    classId = character.Class,
                                    isMe = false,
                                    realm = character.Realm
                                });
                            }
                        }

                        postingList.Add(new
                        {
                            isOwnPosting = false,
                            postingId = posting.DBPosting.ObjectId,
                            creatorCharacterId = posting.DBPosting.CreatorCharacterId,
                            creatorName = posting.DBPosting.CreatorName,
                            activityType = posting.ActivityType.ToString(),
                            groupSize = LfgPostingApiMapper.BuildGroupSizeLabel(posting),
                            timeType = posting.TimeType.ToString(),
                            objective = posting.DBPosting.Objective,
                            neededRoles = posting.Roles.Select(role => new
                            {
                                dbRole = new
                                {
                                    id = role.DBRole.ObjectId,
                                    role = role.DBRole.Role,
                                    countNeeded = role.DBRole.CountNeeded,
                                    postingId = role.DBRole.PostingId,
                                },
                                joinRequests = role.JoinRequests.Select(joinRequest =>
                                {
                                    DbCoreCharacter character = requestCharacters.FirstOrDefault(value => value.ObjectId == joinRequest.CharacterId);
                                    if (character == null)
                                    {
                                        return new
                                        {
                                            id = joinRequest.ObjectId,
                                            isPending = joinRequest.IsPending,
                                            isAccepted = joinRequest.IsAccepted,
                                            character = new PostingCharacterDto
                                            {
                                                id = joinRequest.CharacterId,
                                                name = "Deleted",
                                                level = 1,
                                                classId = 1,
                                                isMe = false,
                                                realm = 0
                                            }
                                        };
                                    }

                                    return new
                                    {
                                        id = joinRequest.ObjectId,
                                        isPending = joinRequest.IsPending,
                                        isAccepted = joinRequest.IsAccepted,
                                        character = new PostingCharacterDto
                                        {
                                            id = character.ObjectId,
                                            name = character.Name,
                                            level = character.Level,
                                            classId = character.Class,
                                            isMe = false,
                                            realm = character.Realm
                                        }
                                    };
                                })
                            }),
                            minLevel = posting.DBPosting.MinLevel,
                            maxLevel = posting.DBPosting.MaxLevel,
                            autosplitCoins = posting.DBPosting.AutosplitCoins,
                            autosplitLoot = posting.DBPosting.AutosplitLoot,
                            createdAt = posting.DBPosting.CreatedAt,
                            expiresAt = posting.DBPosting.ExpiresAt,
                            startTime = posting.DBPosting.StartTime,
                            realm = posting.DBPosting.Realm,
                            currentSize = posting.CurrentSize,
                            isFull = posting.IsFull(),
                            isOnline = posting.IsOnline(),
                            ageInMinutes = posting.AgeInMinutes,
                            minutesUntilExpiration = posting.MinutesUntilExpiration,
                            formattedAge = posting.GetFormattedAge(),
                            formattedTimeUntil = posting.GetFormattedTimeUntil(),
                            ageColor = posting.GetAgeColor(),
                            pendingRequestCount = LfgPostingApiMapper.CountPendingRequests(posting),
                            externalCode = posting.DBPosting.ExternalCode,
                            groupMembers = groupMembers
                        });
                    }

                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = true,
                        count = postingList.Count,
                        postings = postingList
                    });
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error retrieving internal LFG postings: {ex.Message}", ex);
                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "An error occurred while retrieving postings"
                    });
                }

                taskCompletionSource.SetResult();
            }, (context: c, taskCompletionSource, ids, upcomingOnly, limit));

            await taskCompletionSource.Task;
        }
    }
}
