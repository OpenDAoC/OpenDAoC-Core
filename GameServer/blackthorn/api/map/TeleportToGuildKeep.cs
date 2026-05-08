using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Keeps;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/map/teleport-guild-keep", "Teleport to your guild's claimed keep from inside a keep")]
    public class TeleportToGuildKeep : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted || Player == null)
            {
                return;
            }

            TaskCompletionSource<object> teleportTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, task) = state;
                task.SetResult(ExecuteTeleport(player));
            }, (Player, teleportTask));

            object result = await teleportTask.Task;
            await c.Response.WriteAsJsonAsync(result);
            taskCompletionSource.SetResult();
        }

        private static object ExecuteTeleport(BTPlayer player)
        {
            if (player.Guild == null)
            {
                return new { success = false, error = "You must be in a guild to use guild keep teleport." };
            }

            if (!player.InKeepArea)
            {
                return new { success = false, error = "You must be inside a keep to use guild keep teleport." };
            }

            if (player.InCombat)
            {
                return new { success = false, error = "You cannot use guild keep teleport while in combat." };
            }

            AbstractGameKeep destinationKeep = player.Guild.ClaimedKeeps?.Count > 0
                ? player.Guild.ClaimedKeeps[0]
                : null;

            if (destinationKeep == null)
            {
                return new { success = false, error = "Your guild does not currently own a keep." };
            }

            if (destinationKeep.CurrentRegion == null || destinationKeep.CurrentZone == null)
            {
                return new { success = false, error = "That keep is not currently available." };
            }

            if (destinationKeep.InCombat)
            {
                return new { success = false, error = "Your guild's keep is under attack and cannot receive teleports." };
            }

            if (destinationKeep.Realm != player.Realm)
            {
                return new { success = false, error = "Your guild's keep is not controlled by your realm." };
            }

            GameLocation currentLocation = new("GuildKeepTeleportStart", player.CurrentRegionID, player.X, player.Y, player.Z);
            var destination = new DbTeleport
            {
                TeleportID = destinationKeep.Name,
                Realm = (int)player.Realm,
                RegionID = destinationKeep.Region,
                X = destinationKeep.X,
                Y = destinationKeep.Y,
                Z = destinationKeep.Z,
                Heading = destinationKeep.Heading
            };

            player.MoveTo(destinationKeep.Region, destinationKeep.X, destinationKeep.Y, destinationKeep.Z, destinationKeep.Heading);
            GameServer.ServerRules.OnPlayerTeleport(player, currentLocation, destination);

            return new
            {
                success = true,
                keepId = destinationKeep.KeepID,
                keepName = destinationKeep.Name
            };
        }
    }
}
