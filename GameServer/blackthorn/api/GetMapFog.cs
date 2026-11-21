using System;
using System.IO;
using System.Threading.Tasks;
using Blackthorn.GS;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.MapFog;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    /// <summary>
    /// The player's BT Map fog of war for one zone: the 128 x 128 reveal grid as base64 bits
    /// (layout in MapFogGrid). The launcher predicts new reveals itself while the map is open, so it
    /// only asks for this when it shows a zone, which keeps the traffic to one small reply per map view.
    /// </summary>
    [APIRoute(APIMethod.POST, "/map/fog", "BT Map fog of war reveal grid for a zone")]
    public class GetMapFog : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            if (c.Response.HasStarted || Player == null)
            {
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            string body = await reader.ReadToEndAsync();
            MapFogDto dto = null;
            try
            {
                dto = JsonConvert.DeserializeObject<MapFogDto>(body);
            }
            catch (JsonException)
            {
            }

            Zone zone = dto == null ? null : WorldMgr.GetZone(dto.zoneId);
            if (zone == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "unknown zone" });
                return;
            }

            if (zone.IsDungeon)
            {
                await c.Response.WriteAsJsonAsync(new { success = true, zoneId = zone.ID, dungeon = true });
                return;
            }

            PlayerMapFog fog = Player.MapFogState;
            byte[] grid = fog?.CopyGrid(zone.ID) ?? new byte[MapFogGrid.ByteCount];
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                zoneId = zone.ID,
                gridSize = MapFogGrid.GridSize,
                zoneWidth = zone.Width,
                zoneHeight = zone.Height,
                revealRadius = MapFogGrid.RevealRadius,
                cells = Convert.ToBase64String(grid),
                // Fake players and bots have no fog; the launcher then shows the zone fully revealed.
                enabled = fog != null,
            });
        }

        internal class MapFogDto
        {
            public ushort zoneId { get; set; }
        }
    }
}
