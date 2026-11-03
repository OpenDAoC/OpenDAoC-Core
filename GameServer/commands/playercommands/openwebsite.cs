using BlackthornLauncher;
using DOL.GS.PacketHandler;
using Newtonsoft.Json;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&open",
        new string[] { "&op" },
        ePrivLevel.Player,
        "The command opens various pages on our website.", 
        "/open wiki",
        "/open charplanner (/open char)",
        "/open rules",
        "/open discord",
        "/open herald",
        "/open account",
        "/open bug (community page for bugs, features, feedback)"
        )]
    public class OpenWebsiteCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "open"))
                return;

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            // These must match the expected string in the launcher
            switch (args[1].ToLower())
            {
                case "wiki":
                case "rules":
                case "discord":
                case "herald":
                    OpenWebsite(client, args[1].ToLower(), "");
                    break;
                case "ch":
                case "cha":
                case "char":
                case "charbuilder":
                case "charplanner":
                case "planner":
                case "builder":
                    OpenWebsite(client, "charbuilder", client.Player.CharacterClass.ID.ToString());
                    break;
                case "bug":
                case "feedback":
                case "feature":
                case "community":
                    OpenWebsite(client, "community", "");
                break;
                default:
                    DisplaySyntax(client);
                    client.Player.Out.SendMessage($"Could not find a web link match with: {args[1]}", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                    break;
            }
        }

        private void OpenWebsite(GameClient client, string link, string param)
        {
            GamePlayer player = client.Player;
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                player.Out.SendMessage($"Please reconnect to the server using the Blackthorn Launcher", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }
            WebSocketMessageDto_OpenWebsite openLink = new WebSocketMessageDto_OpenWebsite()
            {
                Link = link,
                Param = param
            };

            dynamic msg = new
            {
                Type = BTWebSocketMessageType.OpenLink,
                Data = openLink
            };
            string str = JsonConvert.SerializeObject(msg);
            _ = BlackthornWebSocket.SendToLauncherAsync(token, str, maxConnections:1);
        }
    }
}