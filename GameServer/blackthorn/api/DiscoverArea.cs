using System;
using System.IO;
using System.Linq;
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
        internal static string GetDungeonZoneExploreKey(ushort zoneId) => $"{GetExplorationPolygons.DungeonZoneKeyPrefix}{zoneId}";

        private static bool TryGetDungeonZoneId(string npcId, out ushort zoneId)
        {
            zoneId = 0;
            if (string.IsNullOrWhiteSpace(npcId) || !npcId.StartsWith(GetExplorationPolygons.DungeonZoneKeyPrefix))
            {
                return false;
            }

            return ushort.TryParse(
                npcId.Substring(GetExplorationPolygons.DungeonZoneKeyPrefix.Length),
                out zoneId);
        }

        internal static bool TryDiscoverDungeonZone(BTPlayer player, Zone zone, out bool alreadyDiscovered)
        {
            alreadyDiscovered = false;

            if (player == null || zone == null || !zone.IsDungeon)
            {
                return false;
            }

            string zoneKey = GetDungeonZoneExploreKey(zone.ID);
            if (player.ExploreList?.Contains(zoneKey) == true)
            {
                alreadyDiscovered = true;
                return true;
            }

            DBPlayerExplored dbEntity = new DBPlayerExplored
            {
                PlayerID = player.DBCharacter.ObjectId,
                EntityID = zoneKey,
                Type = "dungeonzone",
                Dirty = true
            };
            GameServer.Database.AddObject(dbEntity);

            player.ExploreList ??= new System.Collections.Generic.HashSet<string>();
            player.ExploreList.Add(zoneKey);
            player.OnExplorationChanged();

            var namedProgress = ExplorationProgressService.GetNamedProgress(player, zone.ID);
            int maxProgress = Math.Max(
                1 + namedProgress.max,
                player.ExploreZones.TryGetValue(zone.ID, out ExploreZoneProgress progress)
                    ? progress.max
                    : 0);
            player.ExploreZones[zone.ID] = new ExploreZoneProgress
            {
                current = 1 + namedProgress.current,
                max = maxProgress
            };

            player.Out.SendMessage(
                $"You have discovered {zone.Description}.",
                PacketHandler.eChatType.CT_ScreenCenter,
                PacketHandler.eChatLoc.CL_SystemWindow);
            player.WebSocket.SendPlayerInfo();
            return true;
        }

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

            if (player.IsRiding || player.IsOnHorse) {

                await c.Response.WriteAsJsonAsync(new { success = false, error = "on horse" });
                return;
            }
            if (string.IsNullOrEmpty(dto?.npcId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "missing npcId" });
                return;
            }

            if (TryGetDungeonZoneId(dto.npcId, out ushort dungeonZoneId))
            {
                Zone currentZone = player?.CurrentZone;
                if (currentZone == null || currentZone.ID != dungeonZoneId || !currentZone.IsDungeon)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "area too far away" });
                    return;
                }

                string dungeonZoneKey = GetDungeonZoneExploreKey(dungeonZoneId);
                if (player.ExploreList?.Contains(dungeonZoneKey) != true && (player.IsRiding || player.IsOnHorse))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "dismount required" });
                    return;
                }

                if (!TryDiscoverDungeonZone(player, currentZone, out bool alreadyDungeonDiscovered))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "area not found" });
                    return;
                }

                await c.Response.WriteAsJsonAsync(new { success = true, alreadyDiscovered = alreadyDungeonDiscovered });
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
            if (player.IsRiding || player.IsOnHorse)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "dismount required" });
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
