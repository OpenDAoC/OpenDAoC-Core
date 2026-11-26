using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.MapFog;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    /// <summary>
    /// The player's BT Map fog of war for one zone: the zone's static regions (only when asked, the
    /// launcher keeps them) and the ids of the ones this character has entered. The server reveals
    /// regions on movement and asks an open map to refetch, so this is one small reply per change.
    /// </summary>
    [APIRoute(APIMethod.POST, "/map/fog", "BT Map fog of war: a zone's territories and the ones the player revealed")]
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

            MapRegions.ZoneRegions regions = zone.IsDungeon ? null : MapRegions.Get(zone.ID);
            if (regions == null)
            {
                // Dungeons, cities and housing have no fog.
                await c.Response.WriteAsJsonAsync(new { success = true, zoneId = zone.ID, enabled = false });
                return;
            }

            PlayerMapFog fog = Player.MapFogState;
            ulong mask = fog?.GetRevealed(zone.ID) ?? 0;
            int[] revealed = regions.Regions.Where(r => (mask & MapRegions.Bit(r.Id)) != 0).Select(r => r.Id).ToArray();

            // Hand written so the cached region JSON is not parsed and serialised again per request.
            var json = new StringBuilder(dto.regions ? regions.RegionsJson.Length + 200 : 200);
            json.Append("{\"success\":true,\"zoneId\":").Append(zone.ID)
                // Fake players and bots have no fog; the launcher then shows the zone fully revealed.
                .Append(",\"enabled\":").Append(fog != null ? "true" : "false")
                .Append(",\"regionCount\":").Append(regions.Regions.Length)
                .Append(",\"revealed\":").Append(JsonConvert.SerializeObject(revealed));
            if (fog != null)
            {
                // What charting the whole zone pays this character, or that it was paid.
                MapFogRewards.Reward bonus = MapFogRewards.Price(Player.Level, MapFogRewards.ZoneLevel(zone), ServerProperties.Properties.MONEY_DROP);
                long experience = Player.GainXP && Player.Level < GamePlayer.MAX_LEVEL ? bonus.Experience : 0;
                // Share of the player's own level, as quest rewards show it (ExperienceBar).
                int spanLevel = Math.Min((int)Player.Level, GamePlayer.MAX_LEVEL - 1);
                long span = GamePlayer.GetExperienceAmountForLevel(spanLevel) - GamePlayer.GetExperienceAmountForLevel(spanLevel - 1);
                int veilDust = VeilDustLootGen.CanEarnVeilDust(Player) ? bonus.VeilDust : 0;
                double experiencePercent = span > 0 ? Math.Round(100.0 * experience / span, 1) : 0;
                // Experience and money at half the territories (halfwayAt), Veil Dust at all of them.
                json.Append(",\"halfwayAt\":").Append(PlayerMapFog.HalfwayCount(regions))
                    .Append(",\"halfwayRewarded\":").Append(fog.IsHalfwayRewarded(zone.ID) ? "true" : "false")
                    .Append(",\"completionRewarded\":").Append(fog.IsCompletionRewarded(zone.ID) ? "true" : "false")
                    .Append(",\"bonus\":").Append(JsonConvert.SerializeObject(new { experience, experiencePercent, money = bonus.Money, moneyText = Money.GetString(bonus.Money), veilDust }));
                // Hover info per territory: places and nameds found, monster threat for this player.
                json.Append(",\"territories\":").Append(JsonConvert.SerializeObject(MapTerritoryInfo.For(Player, zone, regions)));
            }
            if (dto.regions)
            {
                json.Append(",\"regions\":").Append(regions.RegionsJson);
            }

            json.Append('}');
            c.Response.ContentType = "application/json; charset=utf-8";
            await c.Response.WriteAsync(json.ToString());
        }

        internal class MapFogDto
        {
            public ushort zoneId { get; set; }
            /// <summary>Include the zone's region shapes (they never change, the launcher asks once per zone).</summary>
            public bool regions { get; set; }
        }
    }
}
