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

            bool promotedOnly = false;
            if (request is IDictionary<string, object> promotedValues && promotedValues.TryGetValue("promotedOnly", out var promotedValue))
            {
                bool.TryParse(promotedValue?.ToString(), out promotedOnly);
            }

            int? limit = null;
            if (request is IDictionary<string, object> limitValues && limitValues.TryGetValue("limit", out var limitValue) && int.TryParse(limitValue?.ToString(), out int parsedLimit) && parsedLimit > 0)
            {
                limit = parsedLimit;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (ids, upcomingOnly, promotedOnly, limit, completionSource) = state;

                try
                {
                    if (promotedOnly)
                    {
                        LFGPostingService.LoadPostingsFromDatabase();
                    }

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

                    if (promotedOnly)
                    {
                        postings = postings
                            .Where(posting => !string.IsNullOrWhiteSpace(posting.DBPosting.PromoteMessage))
                            .ToList();
                    }

                    if (limit.HasValue)
                    {
                        postings = postings.Take(limit.Value).ToList();
                    }

                    Dictionary<string, DbCoreCharacter> charactersById = LfgPostingApiMapper.LoadCharactersById(postings);
                    if (log.IsWarnEnabled)
                        log.WarnFormat("[DBTRACE_CONTEXT] Internal LFG postings: resolved characters via batched SelectObjects<DbCoreCharacter>. postings={0} characters={1}", postings.Count, charactersById.Count);

                    List<object> postingList = new List<object>();
                    foreach (LFGPosting posting in postings)
                    {
                        var groupMembers = new List<object>();
                        DbCoreCharacter ownerCharacter = null;
                        if (!string.IsNullOrEmpty(posting.DBPosting.CreatorCharacterId))
                        {
                            charactersById.TryGetValue(posting.DBPosting.CreatorCharacterId, out ownerCharacter);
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

                                charactersById.TryGetValue(joinRequest.CharacterId, out DbCoreCharacter character);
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
                            groupingMode = posting.DBPosting.GroupingMode,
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
                                    charactersById.TryGetValue(joinRequest.CharacterId, out DbCoreCharacter character);
                                    if (character == null)
                                    {
                                        return new
                                        {
                                            id = joinRequest.ObjectId,
                                            isPending = joinRequest.IsPending,
                                            isAccepted = joinRequest.IsAccepted,
                                            character = LfgPostingApiMapper.CreateDeletedCharacterDto(joinRequest.CharacterId)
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
                            createdAt = LfgPostingApiMapper.AsUtcTimestamp(posting.DBPosting.CreatedAt),
                            expiresAt = LfgPostingApiMapper.AsUtcTimestamp(posting.DBPosting.ExpiresAt),
                            startTime = LfgPostingApiMapper.AsUtcTimestamp(posting.DBPosting.StartTime),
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
                            promoteMessage = posting.DBPosting.PromoteMessage,
                            groupMembers = groupMembers
                        });
                    }

                    completionSource.SetResult(new
                    {
                        success = true,
                        count = postingList.Count,
                        postings = postingList
                    });
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error retrieving internal LFG postings: {ex.Message}", ex);
                    completionSource.SetResult(new
                    {
                        success = false,
                        error = "An error occurred while retrieving postings"
                    });
                }
            }, (ids, upcomingOnly, promotedOnly, limit, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }
}
