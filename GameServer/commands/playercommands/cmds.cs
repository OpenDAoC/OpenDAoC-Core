using System.Collections.Generic;
using DOL.GS.Services;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&cmds",
        ePrivLevel.Player,
        "Displays the most popular player commands.",
        "/cmds")]
    public class CmdsCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const int TopCommandCount = 25;

        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "cmds"))
                return;

            IReadOnlyList<CommandUsageStatsService.CommandUsageCount> commands =
                CommandUsageStatsService.GetTopCommands(TopCommandCount);

            if (commands.Count == 0)
            {
                DisplayMessage(client, "No command usage has been recorded yet.");
                return;
            }

            DisplayMessage(client, "Most popular commands:");

            for (int i = 0; i < commands.Count; i++)
            {
                CommandUsageStatsService.CommandUsageCount command = commands[i];
                DisplayMessage(client, FormatCommandLine(i + 1, command));
            }
        }

        private static string FormatCommandLine(int rank, CommandUsageStatsService.CommandUsageCount command)
        {
            ScriptMgr.GameCommand gameCommand = ScriptMgr.GetCommand($"&{command.CommandName}");
            string description = gameCommand?.m_desc;

            if (string.IsNullOrWhiteSpace(description))
                return $"{rank}. /{command.CommandName} - {command.Count:N0}";

            return $"{rank}. /{command.CommandName} - {command.Count:N0} - {description}";
        }
    }
}
