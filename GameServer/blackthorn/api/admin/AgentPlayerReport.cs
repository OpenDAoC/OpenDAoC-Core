using System;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/agent/reports/player/{name}", "Return a safe account-character report for the Discord agent")]
    public class AgentPlayerReport : IAPIRouteHandler
    {
        public async Task HandleRequest(HttpContext context, TaskCompletionSource completion)
        {
            if (!GetPerfDiagnostics.IsAuthorized(context))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new { success = false, error = "Unauthorized" });
                return;
            }

            string name = Convert.ToString(context.Request.RouteValues["name"])?.Trim();
            if (string.IsNullOrWhiteSpace(name) || name.Length > 48)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new { success = false, error = "Invalid character name" });
                return;
            }

            DbCoreCharacter requested = GameServer.Database.SelectObject<DbCoreCharacter>(DB.Column("Name").IsEqualTo(name));
            if (requested == null)
            {
                await context.Response.WriteAsJsonAsync(new { success = true, found = false, requestedCharacter = name, characters = Array.Empty<object>() });
                return;
            }

            var characters = GameServer.Database.SelectObjects<DbCoreCharacter>(DB.Column("AccountName").IsEqualTo(requested.AccountName))
                .OrderByDescending(character => character.LastPlayed)
                .ThenBy(character => character.Name)
                .Take(50)
                .Select(character => new
                {
                    name = character.Name,
                    realm = character.Realm,
                    realmName = character.Realm switch { 1 => "Albion", 2 => "Midgard", 3 => "Hibernia", _ => "Unknown" },
                    level = character.Level,
                    classId = character.Class,
                    realmLevel = character.RealmLevel,
                    realmRank = $"{(character.RealmLevel + 10) / 10}L{(character.RealmLevel + 10) % 10}",
                    realmPoints = character.RealmPoints,
                    lastPlayed = character.LastPlayed,
                    guildId = string.IsNullOrWhiteSpace(character.GuildID) ? null : character.GuildID,
                    url = $"https://legion.blackthorn-daoc.com/players/{Uri.EscapeDataString(character.Name)}"
                })
                .ToList();

            await context.Response.WriteAsJsonAsync(new { success = true, found = characters.Count > 0, requestedCharacter = name, characters });
        }
    }
}
