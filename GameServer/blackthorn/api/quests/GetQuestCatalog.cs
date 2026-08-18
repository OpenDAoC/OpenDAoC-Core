using Blackthorn.GS;
using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.API.Routes;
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

            List<BTUIQuest> playerQuests = GetQuests.GetPlayerQuests(player);
            HashSet<int> ownedQuestIds = new();
            foreach (BTUIQuest quest in playerQuests)
            {
                ownedQuestIds.Add(quest.ID);
            }

            HashSet<int> finishedQuestIds = new();
            foreach (AbstractQuest quest in player.GetFinishedQuests())
            {
                if (quest is PlayerRewardQuestProgress rewardQuest)
                {
                    finishedQuestIds.Add(rewardQuest.ID);
                }
            }

            bool capQuestXpToPlayerLevel = player.BolsterType == EBolsterType.OldFrontiers && player.Level < player.LevelToUse;
            List<BTUIQuest> quests = GetQuests.GetAvailableQuests(
                player.Realm,
                player.Level,
                capQuestXpToPlayerLevel,
                player,
                ownedQuestIds,
                finishedQuestIds);

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                playerLevel = player.Level,
                quests
            });
        }
    }
}
