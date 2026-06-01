using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System.IO;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/loot-roll/choice", "Choose Roll or Close for an active group loot roll")]
    public class ChooseLootRoll : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            if (c.Response.HasStarted || Player is not BTPlayer player)
                return;

            using var reader = new StreamReader(c.Request.Body);
            string body = await reader.ReadToEndAsync();
            LootRollChoiceDto dto = JsonConvert.DeserializeObject<LootRollChoiceDto>(body);

            if (dto == null || string.IsNullOrWhiteSpace(dto.rollId) || string.IsNullOrWhiteSpace(dto.choice))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid loot roll choice" });
                return;
            }

            if (!GroupLootRollService.TrySubmitChoice(player, dto.rollId, dto.choice, out string error, out LootRollPlayerState state))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error, roll = state });
                return;
            }

            await c.Response.WriteAsJsonAsync(new { success = true, roll = state });
        }
    }

    [APIRoute(APIMethod.GET, "/loot-roll/active", "Get active group loot rolls for the current player")]
    public class GetActiveLootRolls : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            if (c.Response.HasStarted || Player is not BTPlayer player)
                return;

            await c.Response.WriteAsJsonAsync(new LootRollWindowState
            {
                rolls = GroupLootRollService.GetActiveRollsForPlayer(player),
            });
        }
    }

    internal class LootRollChoiceDto
    {
        public string rollId { get; set; }
        public string choice { get; set; }
    }
}
