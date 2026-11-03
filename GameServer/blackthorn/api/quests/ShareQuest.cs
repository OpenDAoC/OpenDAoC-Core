using System.IO;
using System.Threading.Tasks;
using Blackthorn.GS;
using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/quests/share", "Share a quest, or every shareable quest, with your group")]
    public class ShareQuest : InGameRouteHandler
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

            ShareQuestDto dto = JsonConvert.DeserializeObject<ShareQuestDto>(body);
            if (dto == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no quest specified"
                });
                return;
            }

            QuestShareResult result = dto.shareAll
                ? QuestShareService.ShareAllQuests(player)
                : QuestShareService.ShareQuest(player, dto.questId);

            if (!result.Success)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = result.Message,
                    alreadyHasCount = result.AlreadyHasCount,
                    ineligibleCount = result.IneligibleCount
                });
                return;
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                sharedCount = result.TargetCount,
                questCount = result.OfferedQuestCount,
                alreadyHasCount = result.AlreadyHasCount,
                ineligibleCount = result.IneligibleCount,
                message = result.Message
            });
        }
    }

    public class ShareQuestDto
    {
        public int questId
        {
            get;
            set;
        }

        /// <summary>Share every shareable quest instead of a single one.</summary>
        public bool shareAll
        {
            get;
            set;
        }
    }
}
