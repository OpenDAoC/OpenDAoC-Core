using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Blackthorn.GS;
using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/map/discover-area", "Discover an exploration area by NPC id", runOnGameLoop: true)]
    public class DiscoverArea : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no player" });
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            var dto = JsonConvert.DeserializeObject<DiscoverAreaDto>(body);

            if (string.IsNullOrEmpty(dto?.npcId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "missing npcId" });
                return;
            }

            var npc = ExplorationAreaControllerNPC.Areas
                .FirstOrDefault(a => a.InternalID == dto.npcId);

            if (npc == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "area not found" });
                return;
            }
            if (npc.GetDistanceTo(Player) > 50000)
            {
                
                await c.Response.WriteAsJsonAsync(new { success = false, error = "area too far away" });
                return;
            }

            // Already discovered — nothing to do
            if (player.ExploreList?.Contains(npc.InternalID) == true)
            {
                await c.Response.WriteAsJsonAsync(new { success = true, alreadyDiscovered = true });
                return;
            }

            npc.OnEnterArea(player);

            await c.Response.WriteAsJsonAsync(new { success = true, alreadyDiscovered = false });
        }
    }

    internal class DiscoverAreaDto
    {
        public string npcId { get; set; }
    }
}
