using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Quests;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/quests/finish", "Finish a quest", runOnGameLoop: true)]
    public class FinishQuest : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }

            FinishQuestDto dto = JsonConvert.DeserializeObject<FinishQuestDto>(body);
            DQRewardQ quest = player.QuestList.Keys.Where(a => a is DQRewardQ).Select(a => a as DQRewardQ).Where(a => a.ID == dto.questId).FirstOrDefault();
            if (quest == null)
            {

                player.OnQuestsChanged();
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "quest not found"
                });
                return;
            }
            if (quest.DBDataQuest.FinishType != (int)eQuestFinishType.Button)
            {

                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no"
                });
                return;
            }
            if (!quest.GoalsCompleted())
            {
                player.OnQuestsChanged();
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Complete the quest first"
                });
                return;

            }/*
            quest.FinishQuest(player);
            player.WebSocket.SendRefetchQuests();*/
            player.Out.SendQuestRewardWindow(player, player, quest); 
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }

    public class FinishQuestDto
    {
        public int questId
        {
            get;
            set;
        }
    }
}
