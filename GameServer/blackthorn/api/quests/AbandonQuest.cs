using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using DOL.GS.API;
using DOL.GS.Quests;

namespace DOL.GS
{
    public class AbandonQuest
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static async Task Handle(HttpContext c)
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
            DQRewardQ quest = player.QuestList.Keys.Where(a => a is DQRewardQ).Select(a => a as DQRewardQ).Where(a => a.ID == dto.questId).FirstOrDefault();
            if (quest == null)
            {

                player.WebSocket.SendRefetchQuests();
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "quest not found"
                });
                return;
            }
            if (quest.GoalsCompleted())
            {
                player.WebSocket.SendRefetchQuests();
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
