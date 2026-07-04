using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&rumor",
        new[] { "&rumour" },
        ePrivLevel.Player,
        "Toggle nearby quest rumor messages on or off.",
        "/rumor - Toggle nearby quest rumor messages on/off",
        "/rumor on - Enable nearby quest rumor messages",
        "/rumor off - Disable nearby quest rumor messages",
        "/rumour on - Enable nearby quest rumour messages",
        "/rumour off - Disable nearby quest rumour messages")]
    public class QuestRumorCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player is not BTPlayer player)
            {
                client?.Out.SendMessage("This command is only available to players.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            bool enabled;

            if (args.Length < 2)
            {
                enabled = !QuestRumorSettingsService.AreQuestRumorsEnabled(player);
            }
            else
            {
                switch (args[1].ToLowerInvariant())
                {
                    case "on":
                    case "enable":
                    case "enabled":
                        enabled = true;
                        break;
                    case "off":
                    case "disable":
                    case "disabled":
                        enabled = false;
                        break;
                    default:
                        client.Out.SendMessage("Usage: /rumor [on|off]", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                }
            }

            if (!QuestRumorSettingsService.TrySetQuestRumorsEnabled(player, enabled, out string error))
            {
                client.Out.SendMessage(error, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            client.Out.SendMessage(
                enabled
                    ? "Nearby quest rumor messages are now ON."
                    : "Nearby quest rumor messages are now OFF.",
                eChatType.CT_System,
                eChatLoc.CL_SystemWindow);
        }
    }
}
