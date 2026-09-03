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

            if (!ExplorationProgressService.MarkExplored(player, zoneKey, "dungeonzone"))
            {
                return false;
            }

            ExplorationProgressService.RefreshZoneExploreProgress(player, zone);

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
            if (player.IsRiding || player.IsOnHorse)
            {
                return new { success = false, error = "on horse" };
            }

            if (TryGetDungeonZoneId(npcId, out ushort dungeonZoneId))
            {
                Zone currentZone = player?.CurrentZone;
                if (currentZone == null || currentZone.ID != dungeonZoneId || !currentZone.IsDungeon)
                {
                    return new { success = false, error = "area too far away" };
                }

                string dungeonZoneKey = GetDungeonZoneExploreKey(dungeonZoneId);
                if (player.ExploreList?.Contains(dungeonZoneKey) != true && (player.IsRiding || player.IsOnHorse))
                {
                    return new { success = false, error = "dismount required" };
                }

                if (!TryDiscoverDungeonZone(player, currentZone, out bool alreadyDungeonDiscovered))
                {
                    return new { success = false, error = "area not found" };
                }

                return new { success = true, alreadyDiscovered = alreadyDungeonDiscovered };
            }

            var npc = ExplorationAreaControllerNPC.Areas
                .FirstOrDefault(a => a.InternalID == npcId);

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

            npc.OnEnterArea(player);

            return new { success = true, alreadyDiscovered = false };
        }
    }

    internal class DiscoverAreaDto
    {
        public string npcId { get; set; }
    }
}
