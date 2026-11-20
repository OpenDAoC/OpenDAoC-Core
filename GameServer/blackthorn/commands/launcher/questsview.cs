using BlackthornLauncher;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&questsview",
        new[] { "&quests", "&btquestsview", "&qv", "&questview", "/questsview", "/btquestsview", "/qv", "/questview" },
        ePrivLevel.Player,
        "Show or hide the compact BTUI quest tracker. It stays open across logins until you close it.",
        "/quests", "/qv", "/questsview",
        "/btquestsview","/questview")]
    public class QuestLogWindowCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client?.Player;
            if (player == null) return;
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                player.Out.SendMessage(
                    "Please reconnect to the server using the Blackthorn Launcher",
                    eChatType.CT_Advise,
                    eChatLoc.CL_SystemWindow);
                return;
            }

            // "/quests 120" always opens at that size; a bare "/quests" toggles. Either way the
            // choice is remembered on the character and the tracker reopens at the next login.
            if (args.Length > 1 && int.TryParse(args[1], out int parsedScale))
            {
                int scale = parsedScale >= 50 && parsedScale <= 150 ? parsedScale : 100;
                QuestTrackerWindowService.Open(player, scale);
                return;
            }

            if (QuestTrackerWindowService.IsOpen(player))
            {
                QuestTrackerWindowService.Close(player);
                player.Out.SendMessage(
                    "Quest tracker hidden. Type /quests to show it again.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
                return;
            }

            QuestTrackerWindowService.Open(player, QuestTrackerWindowService.GetScale(player));
        }
    }
}
