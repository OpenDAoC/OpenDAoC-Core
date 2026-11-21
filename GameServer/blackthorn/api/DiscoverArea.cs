using System;
using System.IO;
using System.Threading.Tasks;
using Blackthorn.GS;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/map/discover-area", "Discover an exploration area by NPC id")]
    public class DiscoverArea : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            if (c.Response.HasStarted || Player == null)
            {
                return;
            }

            BTPlayer player = Player;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            var dto = JsonConvert.DeserializeObject<DiscoverAreaDto>(body);

            if (string.IsNullOrEmpty(dto?.npcId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "missing npcId" });
                return;
            }

            TaskCompletionSource<object> discoverTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, npcId, task) = state;
                task.SetResult(ExecuteDiscover(player, npcId));
            }, (player, dto.npcId, discoverTask));

            object result = await discoverTask.Task;
            await c.Response.WriteAsJsonAsync(result);
        }

        private static object ExecuteDiscover(BTPlayer player, string npcId)
        {
            // A zone tome's area is unlocked by the tome, never by walking into it.
            if (ExplorationProgressService.TryParseZoneTomeKey(key: npcId, zoneId: out ushort tomeZoneId))
            {
                return ExplorationProgressService.HasZoneTome(player: player, zoneId: tomeZoneId)
                    ? new { success = true, alreadyDiscovered = true, error = (string)null }
                    : new { success = false, alreadyDiscovered = false, error = "requires the zone tome" };
            }

            if (player.IsRiding || player.IsOnHorse)
            {
                return new { success = false, error = "on horse" };
            }

            ExplorationAreaControllerNPC npc = null;
            foreach (ExplorationAreaControllerNPC area in ExplorationAreaControllerNPC.Areas)
            {
                if (area.InternalID == npcId)
                {
                    npc = area;
                    break;
                }
            }

            if (npc == null)
            {
                return new { success = false, error = "area not found" };
            }
            if (npc.GetDistanceTo(player) > 50000)
            {
                return new { success = false, error = "area too far away" };
            }

            // Already discovered — nothing to do
            if (player.ExploreList?.Contains(npc.InternalID) == true)
            {
                return new { success = true, alreadyDiscovered = true };
            }
            if (player.IsRiding || player.IsOnHorse)
            {
                return new { success = false, error = "dismount required" };
            }

            // An area is discovered only inside its own radius. Older launchers asked for it from anywhere in
            // its map fog polygon, which can span most of a zone; the map fog is a separate grid now.
            int radius = npc.Brain is NPCAreaBrain areaBrain ? areaBrain.AggroRange : 0;
            if (radius <= 0 || npc.GetDistanceTo(player) > radius + 100)
            {
                return new { success = false, alreadyDiscovered = false, error = "not inside the area" };
            }

            npc.OnEnterArea(player);

            // Entry can refuse credit (for example below level 2 or with no writable store).
            // Only confirm a discovery that actually reached the player's exploration state.
            return player.ExploreList?.Contains(npc.InternalID) == true
                ? new { success = true, alreadyDiscovered = false, error = (string)null }
                : new { success = false, alreadyDiscovered = false, error = "discovery not granted" };
        }
    }

    internal class DiscoverAreaDto
    {
        public string npcId { get; set; }
    }
}
