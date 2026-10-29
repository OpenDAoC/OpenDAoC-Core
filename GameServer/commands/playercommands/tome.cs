using System;
using System.Collections.Generic;

namespace DOL.GS.Commands
{
    [CmdAttribute("&tome", ePrivLevel.Player,
        "Shows your unlocked and missing zone tomes.", "/tome list [page]")]
    public class TomeCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client.Player is not BTPlayer player)
                return;

            int page = 1;
            if (args.Length < 2 || args.Length > 3
                || !string.Equals(args[1], "list", StringComparison.OrdinalIgnoreCase)
                || (args.Length == 3 && (!int.TryParse(args[2], out page) || page < 1)))
            {
                DisplaySyntax(client);
                return;
            }

            if (IsSpammingCommand(player, "tome"))
                return;

            List<Zone> zones = ZoneTomeCatalog.GetZones(player.Realm);

            HashSet<ushort> unlockedIds = ExplorationProgressService.GetUnlockedZoneTomeIds(player);
            var unlocked = new List<string>();
            var missing = new List<string>();
            foreach (Zone zone in zones)
            {
                string line = $"Tome of {zone.Description} (zone {zone.ID})";
                if (unlockedIds.Contains(zone.ID))
                    unlocked.Add(line);
                else
                    missing.Add(line);
            }

            var lines = new List<string>
            {
                $"Zone tomes available to {GlobalConstants.RealmToName(player.Realm)}",
                $"Unlocked: {unlocked.Count}/{zones.Count} | Missing: {missing.Count}",
                "Progress is shared across your account.",
                " ",
                $"Missing tomes ({missing.Count})"
            };
            if (missing.Count == 0)
                lines.Add("None - you have unlocked every available tome!");
            else
                lines.AddRange(missing);

            lines.Add(" ");
            lines.Add($"Unlocked tomes ({unlocked.Count})");
            if (unlocked.Count == 0)
                lines.Add("None yet.");
            else
                lines.AddRange(unlocked);

            // Detail-window packets have a fixed size; keep every entry reachable.
            const int pageSize = 20;
            int pageCount = (lines.Count + pageSize - 1) / pageSize;
            if (page > pageCount)
            {
                DisplayMessage(client, $"Choose a page from 1 to {pageCount}: /tome list <page>");
                return;
            }

            var pageLines = new List<string> { $"Page {page}/{pageCount} - /tome list <page>" };
            int end = Math.Min(page * pageSize, lines.Count);
            for (int i = (page - 1) * pageSize; i < end; i++)
                pageLines.Add(lines[i]);

            client.Out.SendCustomTextWindow("Your Zone Tomes", pageLines);
        }
    }
}
