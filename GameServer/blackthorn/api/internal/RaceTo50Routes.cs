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
        public string AccountName { get; set; }
        public string CharacterId { get; set; }
        public string CharacterName { get; set; }
        public int Realm { get; set; }
        public string ClassName { get; set; }
        public long SecondsTo50 { get; set; }
        public DateTime ReachedAt { get; set; }
        public long TotalExperience { get; set; }
        public long GroupedExperience { get; set; }
        public Dictionary<string, long> GroupMembers { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool IsSolo => TotalExperience > 0 && GroupedExperience == 0;
        public bool IsGrouped => GroupedExperience > 0;
    }

    public sealed class RaceTo50EntryDto
    {
        public string playerName { get; set; }
        public string className { get; set; }
        public int realm { get; set; }
        public long secondsTo50 { get; set; }
        public DateTime reachedAt { get; set; }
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
        public long secondsTo50 { get; set; }
        public int rank { get; set; }
        public int totalCompetitors { get; set; }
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
                grouped[realm] = runs.Where(r => r.Realm == realm && r.IsGrouped)
                    .OrderBy(r => r.SecondsTo50).ThenBy(r => r.ReachedAt).Take(10).Select(ToEntry).ToList();
                solo[realm] = runs.Where(r => r.Realm == realm && r.IsSolo)
                    .GroupBy(r => r.ClassName, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.OrderBy(r => r.SecondsTo50).ThenBy(r => r.ReachedAt).First())
                    .OrderBy(r => r.ClassName).Select(ToEntry).ToList();
            }
            return new RaceTo50LeaderboardDto { generatedAt = DateTime.UtcNow, grouped = grouped, solo = solo };
        }

        public static object GetAccountRanking(string accountName)
        {
            List<RaceTo50Run> runs = GetRuns();
            List<RaceTo50RankingDto> grouped = new();
            List<RaceTo50RankingDto> solo = new();
            foreach (RaceTo50Run run in runs.Where(r => r.AccountName.Equals(accountName, StringComparison.OrdinalIgnoreCase)))
            {
                if (run.IsGrouped)
                    grouped.Add(Rank(run, runs.Where(r => r.Realm == run.Realm && r.IsGrouped)
                        .OrderBy(r => r.SecondsTo50).ThenBy(r => r.ReachedAt).ToList()));
                if (run.IsSolo)
                    solo.Add(Rank(run, runs.Where(r => r.Realm == run.Realm && r.IsSolo &&
                        r.ClassName.Equals(run.ClassName, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(r => r.SecondsTo50).ThenBy(r => r.ReachedAt).ToList()));
            }
            return new { success = true, grouped = grouped.OrderBy(r => r.rank), solo = solo.OrderBy(r => r.realm).ThenBy(r => r.className) };
        }

        private static RaceTo50RankingDto Rank(RaceTo50Run run, List<RaceTo50Run> track) => new()
        {
            playerName = run.CharacterName, className = run.ClassName, realm = run.Realm,
            secondsTo50 = run.SecondsTo50,
            rank = track.FindIndex(candidate => candidate.CharacterId == run.CharacterId) + 1,
            totalCompetitors = track.Count
        };

        private static Dictionary<int, List<RaceTo50EntryDto>> EmptyRealmMap() => new()
        {
            [1] = new(), [2] = new(), [3] = new()
        };

        private static RaceTo50EntryDto ToEntry(RaceTo50Run run) => new()
        {
            playerName = run.CharacterName, className = run.ClassName, realm = run.Realm,
            secondsTo50 = run.SecondsTo50, reachedAt = run.ReachedAt,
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

                List<RaceTo50Run> runs = new();
                foreach (var character in byCharacter)
                {
                    DbTimeXLevel finish = character.Value.Where(r => r.Character_Level == 50)
                        .OrderBy(r => r.SecondsToLevel).FirstOrDefault();
                    if (finish == null || finish.SecondsToLevel <= 0) continue;
                    RaceTo50Run run = new()
                    {
                        AccountName = finish.AccountName ?? string.Empty, CharacterId = finish.Character_ID,
                        CharacterName = finish.Character_Name, Realm = finish.Character_Realm,
                        ClassName = finish.Character_Class, SecondsTo50 = finish.SecondsToLevel, ReachedAt = finish.RecordedAt
                    };
                    foreach (DbTimeXLevel row in character.Value) AddExperience(row.ExperienceSourceData, run);
                    runs.Add(run);
                }
                _cachedRuns = runs;
                _cacheExpiresAt = DateTime.UtcNow.AddSeconds(30);
                return _cachedRuns;
            }
        }

        private static void AddExperience(string json, RaceTo50Run run)
        {
            if (string.IsNullOrWhiteSpace(json) || json == "{}") return;
            try
            {
                JObject data = JObject.Parse(json);
                run.TotalExperience += data.Value<long?>("total") ?? 0;
                if (data["groupSize"] is JObject sizes)
                    foreach (JProperty item in sizes.Properties())
                        if (int.TryParse(item.Name, out int size) && size > 1) run.GroupedExperience += item.Value.Value<long>();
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
