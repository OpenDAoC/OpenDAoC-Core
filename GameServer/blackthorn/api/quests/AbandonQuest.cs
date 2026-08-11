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
    [APIRoute(APIMethod.POST, "/quests/abandon", "Abandon a quest")]
    public class AbandonQuest : InGameRouteHandler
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

            AbandonQuestDto dto = JsonConvert.DeserializeObject<AbandonQuestDto>(body);
            PlayerRewardQuestProgress quest = player.QuestList.Keys.Where(a => a is PlayerRewardQuestProgress).Select(a => a as PlayerRewardQuestProgress).Where(a => a.ID == dto.questId).FirstOrDefault();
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
            if (quest.GoalsCompleted())
            {
                player.OnQuestsChanged();
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "You can't abandon a finished quest"
                });
                return;

            }
            quest.AbortQuest();

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }

    public class AbandonQuestDto
    {
        public int questId
        {
            get;
            set;
        }
    }
}
