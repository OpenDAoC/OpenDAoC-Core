using System.Linq;
using DOL.GS;
using DOL.GS.Commands;
using DOL.GS.MapFog;

namespace Blackthorn.Commands
{
    [CmdAttribute(
        "&mapfog",
        ePrivLevel.GM,
        "BT Map fog of war territories in your current zone.",
        "/mapfog - Shows the territory you stand in and how many are revealed.",
        "/mapfog reset - Fogs your current zone again.",
        "/mapfog reveal - Reveals every territory of your current zone.")]
    public sealed class MapFogCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player is not BTPlayer player || player.CurrentZone == null)
            {
                return;
            }

            Zone zone = player.CurrentZone;
            PlayerMapFog fog = player.MapFogState;
            MapRegions.ZoneRegions regions = MapRegions.Get(zone.ID);
            if (fog == null || regions == null)
            {
                DisplayMessage(client, $"{zone.Description} ({zone.ID}) has no map fog.");
                return;
            }

            string action = args.Length > 1 ? args[1].ToLowerInvariant() : "";
            switch (action)
            {
                case "reset":
                    fog.ClearZone(zone.ID);
                    MapFogStorage.Save(fog);
                    fog.OnMove(zone, player.X, player.Y);
                    player.WebSocket?.SendRefetchExplorationPolygons(zone.ID);
                    break;
                case "reveal":
                    fog.RevealAll(zone.ID);
                    MapFogRewards.TryGrant(player, zone);
                    MapFogStorage.Save(fog);
                    player.WebSocket?.SendRefetchExplorationPolygons(zone.ID);
                    break;
                case "":
                    break;
                default:
                    DisplaySyntax(client);
                    return;
            }

            int here = MapRegions.RegionAt(zone.ID, player.X - zone.XOffset, player.Y - zone.YOffset, zone.Width, zone.Height);
            ulong mask = fog.GetRevealed(zone.ID);
            int count = regions.Regions.Count(r => (mask & MapRegions.Bit(r.Id)) != 0);
            string name = regions.Regions.FirstOrDefault(r => r.Id == here)?.Name ?? "none";
            var bonus = MapFogRewards.Price(player.Level, MapFogRewards.ZoneLevel(zone), DOL.GS.ServerProperties.Properties.MONEY_DROP);
            DisplayMessage(client, $"[mapfog] zone {zone.ID} territory {here} ({name}), revealed {count}/{regions.Regions.Length}, "
                + $"halfway bonus {(fog.IsHalfwayRewarded(zone.ID) ? "paid" : "not paid")}, completion bonus {(fog.IsCompletionRewarded(zone.ID) ? "paid" : "not paid")} "
                + $"(priced at level {bonus.Level}: {bonus.Experience:N0} xp, {Money.GetString(bonus.Money)})");
        }
    }
}
