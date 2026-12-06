using System.Collections.Generic;
using DOL.Network;

namespace DOL.GS.Commands
{
    [Cmd(
        "&sameip",
        ePrivLevel.GM,
        "Find players connected from the same IP",
        "/sameip",
        "/sameip next",
        "/sameip prev",
        "/sameip <page>")]
    public class SameIpCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const int MAX_PACKET_BYTES = 2000; // Slightly below the real limit to account for packet header.
        private const int RESERVED_BYTES = 250;    // Caption + footer.
        private const int MAX_PAGE_BYTES = MAX_PACKET_BYTES - RESERVED_BYTES;
        private const string PAGES_PROPERTY = "SAMEIP_PAGES";
        private const string PAGE_INDEX_PROPERTY = "SAMEIP_PAGE_INDEX";

        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                ShowFresh(client);
                return;
            }

            string subcommand = args[1].ToLowerInvariant();

            switch (subcommand)
            {
                case "next":
                    ShowStoredPage(client, relative: 1);
                    break;
                case "prev":
                case "previous":
                    ShowStoredPage(client, relative: -1);
                    break;
                default:
                    if (int.TryParse(subcommand, out int page) && page > 0)
                        ShowStoredPage(client, absolute: page);
                    else
                        DisplayMessage(client, "Usage: /sameip [next|prev|<page>]");

                    break;
            }
        }

        private void ShowFresh(GameClient client)
        {
            List<List<GameClient>> groups = ClientService.Instance.GetSameIpClientGroups();

            if (groups.Count == 0)
            {
                ClearStoredPages(client);
                DisplayMessage(client, "No same-IP groups found.");
                return;
            }

            List<List<string>> pages = BuildPages(groups, MAX_PAGE_BYTES);
            client.Player.TempProperties.SetProperty(PAGES_PROPERTY, pages);
            client.Player.TempProperties.SetProperty(PAGE_INDEX_PROPERTY, 1);
            SendPage(client, pages, 1, groups.Count, CountClients(groups));
        }

        private void ShowStoredPage(GameClient client, int relative = 0, int absolute = 0)
        {
            List<List<string>> pages = client.Player.TempProperties.GetProperty<List<List<string>>>(PAGES_PROPERTY);

            if (pages == null || pages.Count == 0)
            {
                DisplayMessage(client, "No same-IP results stored. Use /sameip first.");
                return;
            }

            int currentPage = client.Player.TempProperties.GetProperty<int>(PAGE_INDEX_PROPERTY);

            if (currentPage < 1)
                currentPage = 1;

            int targetPage = absolute > 0 ? absolute : currentPage + relative;

            if (targetPage < 1)
                targetPage = 1;

            if (targetPage > pages.Count)
                targetPage = pages.Count;

            client.Player.TempProperties.SetProperty(PAGE_INDEX_PROPERTY, targetPage);
            SendPage(client, pages, targetPage, -1, -1);
        }

        private static void SendPage(GameClient client, List<List<string>> pages, int page, int groupCount, int clientCount)
        {
            List<string> pageLines = [.. pages[page - 1]];
            string header = groupCount >= 0
                ? $"Same IPs: {groupCount} group(s), {clientCount} clients (page {page}/{pages.Count})"
                : $"Same IPs (page {page}/{pages.Count})";
            pageLines.Add(string.Empty);
            pageLines.Add($"Page {page}/{pages.Count}. Use /sameip next, /sameip prev, or /sameip <page>");

            client.Out.SendCustomTextWindow(header, pageLines);
        }

        private static void ClearStoredPages(GameClient client)
        {
            if (client.Player == null)
                return;

            client.Player.TempProperties.RemoveProperty(PAGES_PROPERTY);
            client.Player.TempProperties.RemoveProperty(PAGE_INDEX_PROPERTY);
        }

        private static List<List<string>> BuildPages(List<List<GameClient>> groups, int maxBytes)
        {
            List<List<string>> pages = [];
            List<string> current = [];
            int currentBytes = 0;

            for (int i = 0; i < groups.Count; i++)
            {
                List<string> block = BuildBlockLines(groups[i], i + 1);
                int blockBytes = 0;

                foreach (string line in block)
                    blockBytes += LineBytes(line);

                // Fits on a single page: keep the group together.
                if (blockBytes <= maxBytes)
                {
                    int separatorBytes = current.Count > 0 ? LineBytes(string.Empty) : 0;

                    if (currentBytes + separatorBytes + blockBytes > maxBytes)
                    {
                        Flush(pages, ref current, ref currentBytes);
                        separatorBytes = 0;
                    }

                    if (separatorBytes > 0)
                    {
                        current.Add(string.Empty);
                        currentBytes += separatorBytes;
                    }

                    current.AddRange(block);
                    currentBytes += blockBytes;
                    continue;
                }

                // Group too big for one page: split it across pages, repeating the header.
                Flush(pages, ref current, ref currentBytes);

                string header = block[0];
                string contHeader = header + " (cont.)";
                int contHeaderBytes = LineBytes(contHeader);

                current.Add(header);
                currentBytes = LineBytes(header);

                for (int j = 1; j < block.Count; j++)
                {
                    string line = TruncateToBytes(block[j], maxBytes - contHeaderBytes);
                    int lineBytes = LineBytes(line);

                    if (currentBytes + lineBytes > maxBytes)
                    {
                        Flush(pages, ref current, ref currentBytes);
                        current.Add(contHeader);
                        currentBytes = contHeaderBytes;
                    }

                    current.Add(line);
                    currentBytes += lineBytes;
                }
            }

            Flush(pages, ref current, ref currentBytes);

            if (pages.Count == 0)
                pages.Add([]);

            return pages;

            static void Flush(List<List<string>> pages, ref List<string> current, ref int currentBytes)
            {
                if (current.Count == 0)
                    return;

                pages.Add(current);
                current = [];
                currentBytes = 0;
            }

            static int LineBytes(string line)
            {
                return BaseServer.DefaultEncoding.GetByteCount(line) + 1; // +1 for newline
            }

            static string TruncateToBytes(string line, int maxBytes)
            {
                while (line.Length > 0 && LineBytes(line) > maxBytes)
                    line = line[..^1];

                return line;
            }
        }

        private static List<string> BuildBlockLines(List<GameClient> group, int index)
        {
            string ip = group.Count > 0 ? group[0].IpAddress : "(unknown)";
            List<string> lines =
            [
                $"[{index}] IP: {ip} ({group.Count} clients)"
            ];

            foreach (GameClient c in group)
            {
                string account = c.Account?.Name ?? "?";
                string name = c.Player?.Name ?? "?";
                string level = c.Player?.Level.ToString() ?? "?";
                string cls = c.Player?.CharacterClass?.Name ?? "?";
                string zone = c.Player?.CurrentZone?.Description ?? "?";
                string state = c.ClientState.ToString();
                lines.Add($"  - {account} ({name} L{level} {cls}, {zone}) [{state}]");
            }

            return lines;
        }

        private static int CountClients(List<List<GameClient>> groups)
        {
            int total = 0;

            for (int i = 0; i < groups.Count; i++)
                total += groups[i].Count;

            return total;
        }
    }
}
