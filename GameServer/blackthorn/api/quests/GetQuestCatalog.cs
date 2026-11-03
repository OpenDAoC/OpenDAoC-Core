using Blackthorn.GS;
using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Bots;
using DOL.GS.Quests;
using Microsoft.AspNetCore.Http;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/quests/catalog", "Get available player quests")]
    public class GetQuestCatalog : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);

            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no player found" });
                return;
            }

            // As /quests/get: a caller that sends the catalog state it last read (autobots, every minute)
            // gets "unchanged" while nothing the catalog depends on changed, instead of a rebuilt catalog
            // with every Quest Director eligibility check and marker, sent and parsed again.
            bool capQuestXpToPlayerLevel = player.BolsterType == EBolsterType.OldFrontiers && player.Level < player.LevelToUse;
            bool versioned = c.Request.Headers.ContainsKey(GetQuests.CatalogVersionHeader);
            string catalogVersion = versioned ? GetQuests.CatalogStateToken(player, capQuestXpToPlayerLevel) : null;
            if (versioned && string.Equals(c.Request.Headers[GetQuests.CatalogVersionHeader], catalogVersion, System.StringComparison.Ordinal))
            {
                await c.Response.WriteAsJsonAsync(new { success = true, unchanged = true, catalogVersion });
                return;
            }

            HashSet<int> ownedQuestIds;
            HashSet<int> finishedQuestIds;
            if (player is BotPlayer)
            {
                // Bots already hold a compact projected journal. Do not build and retain a
                // second full BTUIQuest graph just to obtain these two id sets.
                GetQuests.GetPlayerQuestIds(player, out ownedQuestIds, out finishedQuestIds);
            }
            else
            {
                // Human players reuse the same QuestStateVersion-keyed snapshot that /quests/get serves.
                GetQuests.QuestResponseSnapshot questSnapshot = GetQuests.GetPlayerQuestSnapshot(player);
                ownedQuestIds = questSnapshot.OwnedQuestIds;
                finishedQuestIds = questSnapshot.FinishedQuestIds;
            }

            List<BTUIQuest> quests = GetQuests.GetAvailableQuests(
                player.Realm,
                player.Level,
                capQuestXpToPlayerLevel,
                player,
                ownedQuestIds,
                finishedQuestIds);

            if (versioned)
                await c.Response.WriteAsJsonAsync(new { success = true, playerLevel = player.Level, quests, catalogVersion });
            else
                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    playerLevel = player.Level,
                    quests
                });
        }
    }
}
