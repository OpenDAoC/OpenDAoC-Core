using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    internal sealed class RaceTo50Run
    {
        private const int SoloExperienceThresholdPercent = 80;
        private const int GroupedExperienceThresholdPercent = 50;

        public string AccountName { get; set; }
        public string CharacterId { get; set; }
        public string CharacterName { get; set; }
        public int Realm { get; set; }
        public string ClassName { get; set; }
        public int Level { get; set; }
        public long SecondsTo50 { get; set; }
        public DateTime ReachedAt { get; set; }
        public bool IsFinished { get; set; }
        public bool IsOnline { get; set; }
        public long TotalExperience { get; set; }
        public long GroupedExperience { get; set; }
        public Dictionary<string, long> GroupMembers { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool IsSoloQualified { get; set; } = true;
        public bool IsGroupedQualified { get; set; } = true;
        public bool IsSolo => IsSoloQualified;
        public bool IsGrouped => GroupedExperience > 0 && IsGroupedQualified;

        public void RecordLevelExperience(long totalExperience, long soloExperience, long groupedExperience, bool hasGroupSizeData)
        {
            if (totalExperience <= 0)
                return;

            // Both requirements are evaluated independently for every level, rather
            // than allowing XP from one level to offset another.
            if (!hasGroupSizeData || soloExperience * 100 < totalExperience * SoloExperienceThresholdPercent)
                IsSoloQualified = false;
            if (!hasGroupSizeData || groupedExperience * 100 < totalExperience * GroupedExperienceThresholdPercent)
                IsGroupedQualified = false;
        }
    }

    public sealed class RaceTo50EntryDto
    {
        public string playerName { get; set; }
        public string className { get; set; }
        public int realm { get; set; }
        public int level { get; set; }
        public long secondsTo50 { get; set; }
        public DateTime? reachedAt { get; set; }
        public bool finished { get; set; }
        public bool online { get; set; }
        public List<string> groupMembers { get; set; }
    }

    public sealed class RaceTo50LeaderboardDto
    {
        public DateTime generatedAt { get; set; }
        public Dictionary<int, List<RaceTo50EntryDto>> grouped { get; set; }
        public Dictionary<int, List<RaceTo50EntryDto>> solo { get; set; }
    }

    public sealed class RaceTo50RankingDto
    {
        public string playerName { get; set; }
        public string className { get; set; }
        public int realm { get; set; }
        public int level { get; set; }
        public long secondsTo50 { get; set; }
        public int rank { get; set; }
        public int totalCompetitors { get; set; }
        public bool finished { get; set; }
        public bool online { get; set; }
    }

    internal static class RaceTo50LeaderboardService
    {
        private const int RaceMode = (int)CharacterMode.RaceTo50;
        private static readonly object CacheLock = new();
        private static DateTime _cacheExpiresAt;
        private static List<RaceTo50Run> _cachedRuns;

        public static RaceTo50LeaderboardDto GetLeaderboard()
        {
            List<RaceTo50Run> runs = GetRuns();
            Dictionary<int, List<RaceTo50EntryDto>> grouped = EmptyRealmMap();
            Dictionary<int, List<RaceTo50EntryDto>> solo = EmptyRealmMap();
            for (int realm = 1; realm <= 3; realm++)
            {
                List<RaceTo50Run> groupedRuns = OrderForRanking(runs.Where(r => r.Realm == realm && r.IsGrouped)).ToList();
                grouped[realm] = groupedRuns.Take(10).Select(ToEntry).ToList();

                List<RaceTo50Run> soloRuns = runs.Where(r => r.Realm == realm && r.IsSolo).ToList();
                solo[realm] = soloRuns.GroupBy(r => r.ClassName, StringComparer.OrdinalIgnoreCase)
                    .Select(g => OrderForRanking(g).First())
                    .OrderBy(r => r.ClassName).ThenBy(r => r.SecondsTo50).Select(ToEntry).ToList();
            }
            return new RaceTo50LeaderboardDto { generatedAt = DateTime.UtcNow, grouped = grouped, solo = solo };
        }

        public static RaceTo50LeaderboardDto RebuildLeaderboard()
        {
            lock (CacheLock)
            {
                _cachedRuns = null;
                _cacheExpiresAt = DateTime.MinValue;
            }

            return GetLeaderboard();
        }

        public static object GetAccountRanking(string accountName)
        {
            List<RaceTo50Run> runs = GetRuns();
            List<RaceTo50RankingDto> grouped = new();
            List<RaceTo50RankingDto> solo = new();
            foreach (RaceTo50Run run in runs.Where(r => r.AccountName.Equals(accountName, StringComparison.OrdinalIgnoreCase)))
            {
                if (run.IsGrouped)
                    grouped.Add(Rank(run, OrderForRanking(runs.Where(r => r.Realm == run.Realm && r.IsGrouped)).ToList()));
                if (run.IsSolo)
                    solo.Add(Rank(run, OrderForRanking(runs.Where(r => r.Realm == run.Realm && r.IsSolo &&
                        r.ClassName.Equals(run.ClassName, StringComparison.OrdinalIgnoreCase))).ToList()));
            }
            return new { success = true, grouped = grouped.OrderBy(r => r.rank), solo = solo.OrderBy(r => r.realm).ThenBy(r => r.className) };
        }

        private static RaceTo50RankingDto Rank(RaceTo50Run run, List<RaceTo50Run> track) => new()
        {
            playerName = run.CharacterName, className = run.ClassName, realm = run.Realm,
            level = run.Level, secondsTo50 = run.SecondsTo50,
            finished = run.IsFinished, online = run.IsOnline,
            rank = track.FindIndex(candidate => candidate.CharacterId == run.CharacterId) + 1,
            totalCompetitors = track.Count
        };

        private static IOrderedEnumerable<RaceTo50Run> OrderForRanking(IEnumerable<RaceTo50Run> runs) => runs
            .OrderByDescending(r => r.Level)
            .ThenBy(r => r.SecondsTo50)
            .ThenBy(r => r.ReachedAt);

        private static Dictionary<int, List<RaceTo50EntryDto>> EmptyRealmMap() => new()
        {
            [1] = new(), [2] = new(), [3] = new()
        };

        private static RaceTo50EntryDto ToEntry(RaceTo50Run run) => new()
        {
            playerName = run.CharacterName, className = run.ClassName, realm = run.Realm,
            level = run.Level, secondsTo50 = run.SecondsTo50,
            reachedAt = run.IsFinished ? run.ReachedAt : null,
            finished = run.IsFinished, online = run.IsOnline,
            groupMembers = run.GroupMembers.OrderByDescending(m => m.Value).Select(m => m.Key).Take(7).ToList()
        };

        private static List<RaceTo50Run> GetRuns()
        {
            lock (CacheLock)
            {
                if (_cachedRuns != null && DateTime.UtcNow < _cacheExpiresAt)
                    return _cachedRuns;

                var rows = GameServer.Database.SelectObjects<DbTimeXLevel>(DB.Column("CharacterModes").IsNotEqualTo(0));
                Dictionary<string, List<DbTimeXLevel>> byCharacter = new(StringComparer.OrdinalIgnoreCase);
                foreach (DbTimeXLevel row in rows)
                {
                    if ((row.CharacterModes & RaceMode) == 0 || string.IsNullOrWhiteSpace(row.Character_ID)) continue;
                    if (!byCharacter.TryGetValue(row.Character_ID, out List<DbTimeXLevel> values))
                        byCharacter[row.Character_ID] = values = new();
                    values.Add(row);
                }

                Dictionary<string, GamePlayer> onlinePlayers = new(StringComparer.OrdinalIgnoreCase);
                foreach (GamePlayer player in ClientService.Instance.GetPlayers())
                {
                    if (player?.DBCharacter == null || !player.HasCharacterMode(CharacterMode.RaceTo50))
                        continue;

                    onlinePlayers[player.ObjectId] = player;
                }

                var characters = GameServer.Database.SelectObjects<DbCoreCharacter>(DB.Column("CharacterModes").IsNotEqualTo(0));
                List<RaceTo50Run> runs = new();
                HashSet<string> includedCharacterIds = new(StringComparer.OrdinalIgnoreCase);
                foreach (DbCoreCharacter character in characters)
                {
                    if ((character.CharacterModes & RaceMode) == 0 || string.IsNullOrWhiteSpace(character.ObjectId))
                        continue;

                    byCharacter.TryGetValue(character.ObjectId, out List<DbTimeXLevel> characterRows);
                    characterRows ??= new List<DbTimeXLevel>();
                    characterRows.Sort((first, second) => first.SecondsToLevel.CompareTo(second.SecondsToLevel));
                    DbTimeXLevel finish = characterRows.Find(row => row.Character_Level == 50 && row.SecondsToLevel > 0);
                    onlinePlayers.TryGetValue(character.ObjectId, out GamePlayer onlinePlayer);

                    RaceTo50Run run = new()
                    {
                        AccountName = finish?.AccountName ?? character.AccountName ?? string.Empty,
                        CharacterId = character.ObjectId,
                        CharacterName = finish?.Character_Name ?? character.Name,
                        Realm = finish?.Character_Realm ?? character.Realm,
                        ClassName = finish?.Character_Class ?? ((eCharacterClass)character.Class).ToString(),
                        Level = onlinePlayer?.Level ?? character.Level,
                        SecondsTo50 = finish?.SecondsToLevel ?? onlinePlayer?.PlayedTime ?? character.PlayedTime,
                        ReachedAt = finish?.RecordedAt ?? DateTime.MinValue,
                        IsFinished = finish != null,
                        IsOnline = onlinePlayer != null
                    };

                    includedCharacterIds.Add(character.ObjectId);
                    if (IsBaseClass(run.ClassName))
                        continue;

                    foreach (DbTimeXLevel row in characterRows)
                        AddExperience(row.ExperienceSourceData, run);

                    if (onlinePlayer is BTPlayer btPlayer)
                        AddExperience(btPlayer.Settings?.ExperienceSourceDataThisLevel, run);

                    runs.Add(run);
                }

                foreach (GamePlayer onlinePlayer in onlinePlayers.Values)
                {
                    if (includedCharacterIds.Contains(onlinePlayer.ObjectId))
                        continue;

                    RaceTo50Run run = new()
                    {
                        AccountName = onlinePlayer.AccountName,
                        CharacterId = onlinePlayer.ObjectId,
                        CharacterName = onlinePlayer.Name,
                        Realm = onlinePlayer.DBCharacter.Realm,
                        ClassName = ((eCharacterClass)onlinePlayer.CharacterClass.ID).ToString(),
                        Level = onlinePlayer.Level,
                        SecondsTo50 = onlinePlayer.PlayedTime,
                        IsOnline = true
                    };

                    if (IsBaseClass(run.ClassName))
                        continue;

                    if (byCharacter.TryGetValue(onlinePlayer.ObjectId, out List<DbTimeXLevel> onlineRows))
                        foreach (DbTimeXLevel row in onlineRows)
                            AddExperience(row.ExperienceSourceData, run);

                    if (onlinePlayer is BTPlayer btPlayer)
                        AddExperience(btPlayer.Settings?.ExperienceSourceDataThisLevel, run);

                    runs.Add(run);
                }
                _cachedRuns = runs;
                _cacheExpiresAt = DateTime.UtcNow.AddMinutes(5);
                return _cachedRuns;
            }
        }

        private static bool IsBaseClass(string className)
        {
            if (!Enum.TryParse(className, true, out eCharacterClass classId))
                return false;

            ICharacterClass characterClass = ScriptMgr.FindCharacterClass((int)classId);
            return characterClass != null && !characterClass.HasAdvancedFromBaseClass();
        }

        private static void AddExperience(string json, RaceTo50Run run)
        {
            if (string.IsNullOrWhiteSpace(json) || json == "{}") return;
            try
            {
                JObject data = JObject.Parse(json);
                long totalExperience = data.Value<long?>("total") ?? 0;
                long soloExperience = 0;
                long groupedExperience = 0;
                bool hasGroupSizeData = data["groupSize"] is JObject;
                run.TotalExperience += totalExperience;
                if (data["groupSize"] is JObject sizes)
                    foreach (JProperty item in sizes.Properties())
                    {
                        if (!int.TryParse(item.Name, out int size))
                            continue;

                        long experience = item.Value.Value<long?>() ?? 0;
                        if (size == 1)
                            soloExperience += experience;
                        else if (size > 1)
                        {
                            groupedExperience += experience;
                            run.GroupedExperience += experience;
                        }
                    }

                run.RecordLevelExperience(totalExperience, soloExperience, groupedExperience, hasGroupSizeData);
                if (data["groupMemberNames"] is JObject members)
                    foreach (JProperty member in members.Properties())
                    {
                        run.GroupMembers.TryGetValue(member.Name, out long existing);
                        run.GroupMembers[member.Name] = existing + member.Value.Value<long>();
                    }
            }
            catch (JsonException) { }
        }
    }

    internal static class RaceTo50RouteAuth
    {
        public static async Task<bool> Authorize(HttpContext context)
        {
            if (context.Request.Headers["BTAPI_KEY"] == ServerProperties.Properties.BTAPI_KEY) return true;
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { success = false, error = "Unauthorized" });
            return false;
        }
    }

    [APIRoute(APIMethod.GET, "/internal/race-to-50", "Race to 50 leaderboard")]
    public sealed class RaceTo50LeaderboardRoute : IAPIRouteHandler
    {
        public async Task HandleRequest(HttpContext context, TaskCompletionSource taskCompletionSource)
        {
            if (await RaceTo50RouteAuth.Authorize(context))
                await context.Response.WriteAsJsonAsync(RaceTo50LeaderboardService.GetLeaderboard());
        }
    }

    [APIRoute(APIMethod.POST, "/internal/race-to-50/account-ranking", "Race to 50 account rankings")]
    public sealed class RaceTo50AccountRankingRoute : IAPIRouteHandler
    {
        public async Task HandleRequest(HttpContext context, TaskCompletionSource taskCompletionSource)
        {
            if (!await RaceTo50RouteAuth.Authorize(context)) return;
            using StreamReader reader = new(context.Request.Body);
            dynamic request = JsonConvert.DeserializeObject(await reader.ReadToEndAsync());
            string accountName = request?.username;
            if (string.IsNullOrWhiteSpace(accountName))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new { success = false, error = "Username is required" });
                return;
            }
            await context.Response.WriteAsJsonAsync(RaceTo50LeaderboardService.GetAccountRanking(accountName.Trim()));
        }
    }
}
