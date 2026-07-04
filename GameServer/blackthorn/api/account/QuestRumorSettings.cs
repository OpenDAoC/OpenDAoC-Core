using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/account/quest-rumors", "Get nearby quest rumor setting")]
    public class GetQuestRumorSettings : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted || string.IsNullOrWhiteSpace(AccountName))
            {
                taskCompletionSource.SetResult();
                return;
            }

            bool enabled = QuestRumorSettingsService.AreQuestRumorsEnabled(AccountName);
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                enabled
            });
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/account/quest-rumors", "Set nearby quest rumor setting")]
    public class SetQuestRumorSettings : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted || string.IsNullOrWhiteSpace(AccountName))
            {
                taskCompletionSource.SetResult();
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            QuestRumorSettingsDto dto = JsonConvert.DeserializeObject<QuestRumorSettingsDto>(await reader.ReadToEndAsync());

            if (dto?.enabled == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Missing enabled setting."
                });
                taskCompletionSource.SetResult();
                return;
            }

            bool success = QuestRumorSettingsService.TrySetQuestRumorsEnabled(AccountName, dto.enabled.Value, out string error);
            await c.Response.WriteAsJsonAsync(new
            {
                success,
                enabled = QuestRumorSettingsService.AreQuestRumorsEnabled(AccountName),
                error
            });
            taskCompletionSource.SetResult();
        }
    }

    public class QuestRumorSettingsDto
    {
        public bool? enabled { get; set; }
    }
}
