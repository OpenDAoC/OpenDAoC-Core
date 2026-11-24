using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.API.Realtime;
using DOL.GS.PacketHandler;

namespace DOL.GS.Services
{
    /// <summary>
    /// The moment a species goes into a character's bestiary (digging its body, see /dig): kept quiet on
    /// purpose, no spell effects. A sound, one line of floating text (or a screen-centre line without the
    /// launcher), and in chat what the discovery reveals (where it lives, its drops now open in /items, how
    /// much of the zone's bestiary is found).
    /// </summary>
    public static class BestiaryDiscoveryFeedback
    {
        private const int MaxNamedDrops = 4;

        public static void Celebrate(GamePlayer player, GameObject body)
        {
            string species = body.Name;
            string headline = $"New bestiary entry: {species}";

            player.Out.SendPlaySound(eSoundType.Craft, 0x04);

            if (player is BTPlayer launcherPlayer &&
                LauncherHubConnectionStore.HasConnectionsForAccount(player.Client?.Account?.Name))
                launcherPlayer.WebSocket?.SendFloatingUiEvent(FloatingUiEventType.QuestStepProgress, stepDisplayText: headline);
            else
                player.Out.SendMessage(headline + "!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);

            foreach (string line in DescribeDiscovery(player, species, player.CurrentZone))
                player.Out.SendMessage(line, eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            if (player is BTPlayer btPlayer && player.CurrentZone != null)
                btPlayer.WebSocket?.SendRefetchExplorationPolygons(player.CurrentZone.ID);
        }

        internal static List<string> DescribeDiscovery(GamePlayer player, string species, Zone zone)
        {
            var lines = new List<string> { $"Bestiary updated: {species} added to your bestiary and item database." };
            var homes = ZoneBestiary.ForSpecies(species).ToList();

            var zoneNames = homes
                .Select(h => WorldMgr.GetZone(h.zoneId)?.Description)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (zoneNames.Count > 0)
                lines.Add($"  Lives in: {string.Join(", ", zoneNames.Take(3))}{(zoneNames.Count > 3 ? $" and {zoneNames.Count - 3} more" : "")}");

            var drops = homes
                .SelectMany(h => h.entry.drops)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (drops.Count > 0)
            {
                string named = string.Join(", ", drops.Take(MaxNamedDrops));
                string more = drops.Count > MaxNamedDrops ? $" and {drops.Count - MaxNamedDrops} more" : "";
                lines.Add($"  Revealed in /items: {named}{more}");
            }

            if (zone != null)
            {
                var roster = ZoneBestiary.ForZone(zone.ID);
                if (roster.Count > 0)
                {
                    int found = roster.Count(e => Bestiary.HasDiscovered(player, e.name));
                    lines.Add(found >= roster.Count
                        ? $"  {zone.Description} bestiary complete: all {roster.Count} creatures found!"
                        : $"  {zone.Description} bestiary: {found} of {roster.Count} creatures found.");
                }
            }

            lines.Add($"  Bodies of {species} no longer appear for you.");
            return lines;
        }
    }
}
