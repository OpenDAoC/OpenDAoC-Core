using System;
using Blackthorn.GS;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&explorexp",
        ePrivLevel.Player,
        "Shows how much of this level's exploration experience allowance you have used",
        "/explorexp")]
    public class ExploreXpCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player is not BTPlayer player)
            {
                return;
            }

            long cap = ExplorationAreaControllerNPC.GetExplorationExpCapForLevel(player);
            if (cap <= 0)
            {
                Send(client, "You cannot earn any more experience from exploring at your level.");
                return;
            }

            const int maxPercent = ExplorationAreaControllerNPC.ExplorationExpPercentOfLevel;
            long used = Math.Clamp(player.Settings?.ExplorationExpThisLevel ?? 0, 0, cap);

            // State the earnings against the level as a whole rather than against the allowance:
            // a full allowance is maxPercent of the level, so scale the share of it back down by that.
            double earnedPercent = (double)used / cap * maxPercent;

            Send(client, $"You've earned {earnedPercent:0.#}%, out of a maximum of {maxPercent}% of your level's XP from exploration.");
        }

        private static void Send(GameClient client, string message)
        {
            client.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }
    }
}
