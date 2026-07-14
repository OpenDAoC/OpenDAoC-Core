/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */

using System.Collections.Generic;
using System.Linq;
using DOL.GS.Quests;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&quest",
        new string[] {"&quests", "&completedquests"},
        ePrivLevel.Player,
        "Display a list of your ongoing and completed quests",
        "/quest",
        "/quest completed [page]",
        "/completedquests [page]")]
    public class QuesttCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const int CompletedQuestsPerPage = 20;

        public void OnCommand(GameClient client, string[] args)
        {
            if (client.Player == null)
                return;

            if (IsSpammingCommand(client.Player, "quest"))
                return;

            if (IsCompletedQuestRequest(args))
            {
                DisplayCompletedQuests(client, args);
                return;
            }

            List<AbstractQuest> activeQuests = client.Player.GetActiveQuests();
            List<AbstractQuest> finishedQuests = client.Player.GetFinishedQuests();
            string message = string.Empty;

            if (activeQuests.Count == 0)
                message += "You have no pending quests currently.";
            else
            {
                if (activeQuests.Count < 10)
                {
                    message += $"You are currently working on {activeQuests.Count} quest(s), including:";

                    foreach (AbstractQuest quest in activeQuests)
                    {
                        // Need to protect from too long a list
                        // We'll do an easy sloppy chop at 1500 characters (packet limit is 2048)
                        if (message.Length < 1500)
                            message += $"\n{quest.Name}";
                        else
                            message += string.Empty;
                    }
                }
                else
                    message += $"You are currently working on {activeQuests.Count} quests.";
            }

            message += finishedQuests.Count == 0
                ? "\nYou have not yet completed any quests."
                : $"\nYou have completed {finishedQuests.Count} quest(s). Use '/quest completed' to view them.";

            message += "\nUse the '/journal' command to view your full ongoing and completed quests.";
            DisplayMessage(client, message);
        }

        private static bool IsCompletedQuestRequest(string[] args)
        {
            if (args.Length == 0)
                return false;

            string command = args[0].TrimStart('&').ToLowerInvariant();
            if (command == "completedquests")
                return true;

            return args.Length > 1 && args[1].ToLowerInvariant() is "completed" or "complete" or "done";
        }

        private void DisplayCompletedQuests(GameClient client, string[] args)
        {
            List<AbstractQuest> finishedQuests = client.Player.GetFinishedQuests()
                .OrderBy(quest => quest.Name)
                .ToList();

            if (finishedQuests.Count == 0)
            {
                DisplayMessage(client, "You have not yet completed any quests.");
                return;
            }

            int requestedPage = GetRequestedPage(args);
            int totalPages = (finishedQuests.Count + CompletedQuestsPerPage - 1) / CompletedQuestsPerPage;
            int page = requestedPage < 1 ? 1 : requestedPage;
            page = page > totalPages ? totalPages : page;

            List<string> lines = new()
            {
                $"Completed quests: {finishedQuests.Count}",
                $"Page {page} of {totalPages}",
                string.Empty
            };

            int startIndex = (page - 1) * CompletedQuestsPerPage;
            foreach (AbstractQuest quest in finishedQuests.Skip(startIndex).Take(CompletedQuestsPerPage))
            {
                lines.Add(quest.Name);
            }

            if (totalPages > 1)
            {
                lines.Add(string.Empty);
                if (page > 1)
                    lines.Add($"Previous page: /quest completed {page - 1}");
                if (page < totalPages)
                    lines.Add($"Next page: /quest completed {page + 1}");
            }

            client.Out.SendCustomTextWindow("Completed Quests", lines);
        }

        private static int GetRequestedPage(string[] args)
        {
            for (int i = args.Length - 1; i >= 1; i--)
            {
                if (int.TryParse(args[i], out int page))
                    return page;
            }

            return 1;
        }
    }
}
