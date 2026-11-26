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
        private const int CharacterCacheSeconds = 300;
        private const string CharacterCacheKeyPrefix = "lfg_character_";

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

        internal static Dictionary<string, DbCoreCharacter> LoadCharactersById(IEnumerable<LFGPosting> postings)
        {
            var characterIds = postings
                .Where(posting => posting?.DBPosting != null)
                .Select(posting => posting.DBPosting.CreatorCharacterId)
                .Concat(postings
                    .Where(posting => posting?.Roles != null)
                    .SelectMany(posting => posting.Roles)
                    .Where(role => role?.JoinRequests != null)
                    .SelectMany(role => role.JoinRequests)
                    .Select(request => request.CharacterId))
                .Where(characterId => !string.IsNullOrEmpty(characterId))
                .Distinct()
                .ToList();

            var charactersById = new Dictionary<string, DbCoreCharacter>();
            var missingCharacterIds = new List<string>();

            foreach (string characterId in characterIds)
            {
                DbCoreCharacter cachedCharacter = BTCache.Get<DbCoreCharacter>(GetCharacterCacheKey(characterId));
                if (cachedCharacter != null)
                {
                    charactersById[characterId] = cachedCharacter;
                }
                else
                {
                    missingCharacterIds.Add(characterId);
                }
            }

            if (missingCharacterIds.Count == 0)
            {
                return charactersById;
            }

            foreach (var missingCharacterId in missingCharacterIds.ToList())
            {
                var ingamePlayer = ClientService.Instance.GetPlayerByDBID(missingCharacterId);
                if (ingamePlayer != null)
                {
                    BTCache.Set(GetCharacterCacheKey(ingamePlayer.DBCharacter.ObjectId), () => ingamePlayer.DBCharacter, CharacterCacheSeconds);
                    missingCharacterIds.Remove(missingCharacterId);
                }
            }
            if (missingCharacterIds.Count > 0)
            {
                foreach (DbCoreCharacter character in GameServer.Database
                    .SelectObjects<DbCoreCharacter>(DB.Column("DOLCharacters_ID").IsIn(missingCharacterIds)))
                {
                    charactersById[character.ObjectId] = character;
                    BTCache.Set(GetCharacterCacheKey(character.ObjectId), () => character, CharacterCacheSeconds);
                }
            }

            return charactersById;
        }

        internal static Dictionary<string, DbCoreCharacter> LoadCharactersById(IEnumerable<LfgPostingSnapshot> postings)
        {
            var characterIds = postings
                .Where(posting => posting != null)
                .Select(posting => posting.CreatorCharacterId)
                .Concat(postings
                    .Where(posting => posting?.Roles != null)
                    .SelectMany(posting => posting.Roles)
                    .Where(role => role?.JoinRequests != null)
                    .SelectMany(role => role.JoinRequests)
                    .Select(request => request.CharacterId))
                .Where(characterId => !string.IsNullOrEmpty(characterId))
                .Distinct()
                .ToList();

            var charactersById = new Dictionary<string, DbCoreCharacter>();
            var missingCharacterIds = new List<string>();

            foreach (string characterId in characterIds)
            {
                DbCoreCharacter cachedCharacter = BTCache.Get<DbCoreCharacter>(GetCharacterCacheKey(characterId));
                if (cachedCharacter != null)
                {
                    charactersById[characterId] = cachedCharacter;
                }
                else
                {
                    missingCharacterIds.Add(characterId);
                }
            }

            if (missingCharacterIds.Count == 0)
            {
                return charactersById;
            }

            foreach (DbCoreCharacter character in GameServer.Database
                .SelectObjects<DbCoreCharacter>(DB.Column("DOLCharacters_ID").IsIn(missingCharacterIds)))
            {
                charactersById[character.ObjectId] = character;
                BTCache.Set(GetCharacterCacheKey(character.ObjectId), () => character, CharacterCacheSeconds);
            }

            return charactersById;
        }

        // Leaders and applicants typed in on the website or launcher have no character row;
        // describe them from the details stored on the posting or application.
        internal static void AddTypedCharacters(IEnumerable<LfgPostingSnapshot> postings, Dictionary<string, DbCoreCharacter> charactersById)
        {
            foreach (var posting in postings)
            {
                if (posting == null) continue;
                if (GroupPlannerService.IsTyped(posting.CreatorCharacterId))
                    charactersById[posting.CreatorCharacterId] = new DbCoreCharacter
                    {
                        ObjectId = posting.CreatorCharacterId, Name = posting.CreatorName, Class = posting.CreatorClass,
                        Level = posting.CreatorLevel, Realm = posting.Realm, AccountName = posting.CreatorAccountName
                    };
                foreach (var role in posting.Roles ?? new List<LfgPostingRoleSnapshot>())
                    foreach (var request in role.JoinRequests ?? new List<LfgJoinRequestSnapshot>())
                        if (GroupPlannerService.IsTyped(request.CharacterId))
                            charactersById[request.CharacterId] = new DbCoreCharacter
                            {
                                ObjectId = request.CharacterId, Name = request.CharacterName, Class = request.ClassId,
                                Level = request.Level, Realm = posting.Realm, AccountName = request.AccountName
                            };
            }
        }

        private static string GetCharacterCacheKey(string characterId)
        {
            return $"{CharacterCacheKeyPrefix}{characterId}";
        }

        internal static PostingCharacterDto CreateDeletedCharacterDto(string characterId)
        {
            return new PostingCharacterDto()
            {
                id = characterId,
                name = "Deleted",
                level = 1,
                classId = 1,
                isMe = false,
                realm = 0
            };
        }

        internal static DateTime AsUtcTimestamp(DateTime value)
        {
            return value.Kind == DateTimeKind.Utc
                ? value
                : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }

        internal static int GetAgeInMinutes(LfgPostingSnapshot posting)
        {
            return (int)(DateTime.UtcNow - posting.CreatedAt).TotalMinutes;
        }

        internal static int GetMinutesUntilExpiration(LfgPostingSnapshot posting)
        {
            return (int)(posting.ExpiresAt - DateTime.UtcNow).TotalMinutes;
        }

        internal static string GetFormattedAge(LfgPostingSnapshot posting)
        {
            int age = GetAgeInMinutes(posting);
            if (age < 1)
                return "just now";
            if (age == 1)
                return "1 minute ago";
            if (age < 60)
                return $"{age} minutes ago";

            int hours = age / 60;
            int minutes = age % 60;
            if (hours == 1)
                return minutes == 0 ? "1 hour ago" : $"1 hour {minutes} min ago";

            return minutes == 0 ? $"{hours} hours ago" : $"{hours} hours {minutes} min ago";
        }

        internal static string GetFormattedTimeUntil(LfgPostingSnapshot posting)
        {
            int until = (int)(posting.StartTime - DateTime.UtcNow).TotalMinutes;
            if (until < 0)
                return "expired";
            if (until < 60)
                return $"{until} minutes";

            int totalHours = until / 60;
            int minutes = until % 60;

            if (totalHours < 24)
            {
                if (totalHours == 1)
                    return minutes == 0 ? "1 hour" : $"1 hour {minutes} mins";

                return minutes == 0 ? $"{totalHours} hours" : $"{totalHours} hours {minutes} mins";
            }

            int days = totalHours / 24;
            int hours = totalHours % 24;

            if (days == 1)
                return hours == 0 ? "1 day" : $"1 day {hours} hours";

            return hours == 0 ? $"{days} days" : $"{days} days {hours} hours";
        }

        internal static string GetAgeColor(LfgPostingSnapshot posting)
        {
            int age = GetAgeInMinutes(posting);
            int remaining = GetMinutesUntilExpiration(posting);

            if (remaining <= 15 || age > 90)
                return "red";

            if (age >= 30 && age <= 90)
                return "yellow";

            return "green";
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

            var idsParam = c.Request.Query["ids"].ToString();
            var accountName = AccountName;
            try
            {
                var postings = LFGPostingService.Instance.GetAllPostingSnapshots() ?? new List<LfgPostingSnapshot>();
                if (!string.IsNullOrEmpty(idsParam))
                {
                    var ids = idsParam.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                    postings = postings.Where(p => ids.Contains(p.PostingId)).ToList();
                }

                // Friends/guild/alliance-only groups are left out for everyone else.
                var viewer = LfgViewer.ForAccount(accountName);
                postings = postings.Where(p => LfgVisibilityRules.CanView(p, viewer)).ToList();

                Dictionary<string, DbCoreCharacter> charactersById = LfgPostingApiMapper.LoadCharactersById(postings);
                LfgPostingApiMapper.AddTypedCharacters(postings, charactersById);

                List<object> postingList = new List<object>();
                foreach (var p in postings)
                {
                    var groupMembers = new List<object>();
                    DbCoreCharacter ownerCharacter = null;
                    if (!string.IsNullOrEmpty(p.CreatorCharacterId))
                    {
                        charactersById.TryGetValue(p.CreatorCharacterId, out ownerCharacter);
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
                            charactersById.TryGetValue(request.CharacterId, out DbCoreCharacter character);
                            if (character == null) continue;
                            groupMembers.Add(new PostingCharacterDto()
                            {
                                id = character.ObjectId,
                                name = character.Name,
                                level = character.Level,
                                classId = character.Class,
                                realm = character.Realm
                            });
                        }
                    }

                    var ownsPosting = ownerCharacter?.AccountName == accountName;
                    var postingDto = new
                    {
                        isOwnPosting = ownsPosting,
                        postingId = p.PostingId,
                        creatorCharacterId = p.CreatorCharacterId,
                        creatorName = p.CreatorName,
                        activityType = p.ActivityType,
                        groupingMode = p.GroupingMode,
                        groupSize = p.GroupSize,
                        timeType = p.TimeType,
                        objective = p.Objective,
                        neededRoles = p.Roles.Select(a => new
                        {
                            dbRole = new
                            {
                                id = a.Id,
                                role = a.Role,
                                countNeeded = a.CountNeeded,
                                postingId = a.PostingId,

                            },
                            joinRequests = a.JoinRequests.Select(b =>
                            {
                                charactersById.TryGetValue(b.CharacterId, out DbCoreCharacter character);
                                if (character == null)
                                {
                                    return new
                                    {
                                        id = b.Id,
                                        isPending = b.IsPending,
                                        isAccepted = b.IsAccepted,
                                        character = LfgPostingApiMapper.CreateDeletedCharacterDto(b.CharacterId)
                                    };

                                }
                                return new
                                {
                                    id = b.Id,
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
                        minLevel = p.MinLevel,
                        maxLevel = p.MaxLevel,
                        autosplitCoins = p.AutosplitCoins,
                        autosplitLoot = p.AutosplitLoot,
                        createdAt = LfgPostingApiMapper.AsUtcTimestamp(p.CreatedAt),
                        expiresAt = LfgPostingApiMapper.AsUtcTimestamp(p.ExpiresAt),
                        startTime = LfgPostingApiMapper.AsUtcTimestamp(p.StartTime),
                        realm =  p.Realm,
                        currentSize = p.CurrentSize,
                        isFull = p.IsFull,
                        isOnline = p.IsOnline,
                        ageInMinutes = LfgPostingApiMapper.GetAgeInMinutes(p),
                        minutesUntilExpiration = LfgPostingApiMapper.GetMinutesUntilExpiration(p),
                        formattedAge = LfgPostingApiMapper.GetFormattedAge(p),
                        formattedTimeUntil = LfgPostingApiMapper.GetFormattedTimeUntil(p),
                        ageColor = LfgPostingApiMapper.GetAgeColor(p),
                        pendingRequestCount = p.PendingRequestCount,
                        externalCode = p.ExternalCode,
                        promoteMessage = p.PromoteMessage,
                        endTime = p.EndTime > DateTime.MinValue ? (DateTime?)LfgPostingApiMapper.AsUtcTimestamp(p.EndTime) : null,
                        notes = p.Notes ?? "",
                        discordName = p.DiscordName ?? "",
                         visibilityFlags = p.Visibility,
                        visibility = LfgVisibilityRules.IsRestricted(p) ? LfgVisibilityRules.Describe(p.Visibility) : null,
                        groupMembers =  groupMembers
                    };
                    postingList.Add(postingDto);
                } 

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    count = postingList.Count,
                    postings = postingList
                });

                log.Debug($"[API] Retrieved {postingList.Count} active LFG postings  ");
            }
            catch (Exception ex)
            {
                log.Error($"[API] Error retrieving active LFG postings: {ex.Message}", ex);
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "An error occurred while retrieving postings"
                });
            }

            taskCompletionSource.SetResult();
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
