using BlackthornLauncher;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&tips",
        new[] { "&tip","&bttip", "&bttips" },
        ePrivLevel.Player,
        "Controls in-game tips.",
        "/tips on - Enable tips",
        "/tips off - Disable tips",
        "/tips veteran - Toggle tips between veteran DAoC players and new players (account wide). Veteran players will not see new player tips.")]
    public class TipsCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            if (IsSpammingCommand(client.Player, "tips"))
                return;

            if (args.Length < 2)
            {
                DisplayHelp(client);
                SendTipWindow(client.Player, tipId: -1);
                return;
            }

            switch (args[1].ToLowerInvariant())
            {
                case "on":
                    SetTipsEnabled(client.Player, tipsEnabled: true);
                    break;

                case "off":
                    SetTipsEnabled(client.Player, tipsEnabled: false);
                    break;

                case "veteran":
                    bool veteran = !client.Account.TipsVeteran;
                    client.Account.TipsVeteran = veteran;
                    GameServer.Database.SaveObject(client.Account);
                    client.Player.Out.SendMessage(
                        veteran
                            ? "Your tips are now tailored for Veteran DAOC players."
                            : "Your tips are now tailored for New players.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    break;

                default:
                    DisplayHelp(client);
                    break;
            }
        }

        private void DisplayHelp(GameClient client)
        {
            client.Out.SendMessage("Use '/tips on' or '/tips off' to enable or disable automatic in-game tips.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("Use '/tips veteran' to toggle off newbie tips (account wide). Veteran players will not see new player tips.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public static void SetTipsEnabled(GamePlayer player, bool tipsEnabled)
        {
            if (player == null)
                return;

            player.HideTips = !tipsEnabled;
            GameServer.Database.SaveObject(player.Client.Account);
            player.Out.SendMessage(
                tipsEnabled ? "Tips are now enabled." : "Tips are now disabled.",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public static bool TrySetTipsEnabled(string accountName, bool tipsEnabled, out string error)
        {
            error = string.Empty;
            string normalizedAccountName = accountName?.Trim();

            if (string.IsNullOrWhiteSpace(normalizedAccountName))
            {
                error = "Account not found.";
                return false;
            }

            GameClient client = ClientService.Instance.GetClientFromAccountName(normalizedAccountName);

            if (client?.Player != null)
            {
                SetTipsEnabled(client.Player, tipsEnabled);
                return true;
            }

            DbAccount account = client?.Account ?? GameServer.Database.FindObjectByKey<DbAccount>(normalizedAccountName);

            if (account == null)
            {
                error = "Account not found.";
                return false;
            }

            account.HideTips = !tipsEnabled;
            GameServer.Database.SaveObject(account);
            return true;
        }

        public static void SendTipWindow(GamePlayer gamePlayer, int tipId)
        {
            if (gamePlayer is not BTPlayer player)
                return;

            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                player.Out.SendMessage("Please reconnect to the server using the Blackthorn Launcher", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            WebSocketMessageDto_OpenTip dto = new WebSocketMessageDto_OpenTip()
            {
                WindowName = "Tips",
                TipID = tipId,
            };

            BlackthornWebSocket.PushOpenWindow(token, dto, extraData: new { dto.TipID });
        }
    }
}
