using BlackthornLauncher;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Tips;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&tips",
        new[] { "&tip","&bttip", "&bttips" },
        ePrivLevel.Player,
        "Controls in-game tips.",
        "/tips - Browse all tips",
        "/tips on - Enable tips",
        "/tips off - Disable all tips (none pop up on actions or horse routes)",
        "/tips reset - Show tips your account has already seen again",
        "/tips status - How many tips your account has seen, and any waiting to show",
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
                SendTipWindow(client.Player, tipId: -1, TipWindowMode.Browse);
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

                case "status":
                    int[] seen = TipService.GetSeen(client.Account);
                    int[] pending = TipService.GetPending(client.Account);
                    client.Player.Out.SendMessage(
                        $"Tips are {(client.Account.HideTips ? "off" : "on")}. Seen {seen.Length} of {TipCatalog.Tips.Count}: {(seen.Length > 0 ? string.Join(", ", seen) : "none")}. Waiting: {(pending.Length > 0 ? string.Join(", ", pending) : "none")}.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    break;

                case "reset":
                    TipService.ResetSeen(client.Account);
                    client.Player.Out.SendMessage("Tips you have already seen will show again when they come up.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
            client.Out.SendMessage("Tips pop up once per account when you first do something they are about, and while riding a horse route.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("Use '/tips off' to turn all of them off, '/tips on' to turn them back on, and '/tips reset' to see them again.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("Use '/tips veteran' to toggle off newbie tips (account wide). Veteran players will not see new player tips.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public static void SetTipsEnabled(GamePlayer player, bool tipsEnabled)
        {
            if (player == null)
                return;

            player.HideTips = !tipsEnabled;
            GameServer.Database.SaveObject(player.Client.Account);

            if (!tipsEnabled)
                TipService.ClearPending(player.Client.Account);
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

            if (!tipsEnabled)
                TipService.ClearPending(account);

            return true;
        }

        public static void SendTipWindow(GamePlayer gamePlayer, int tipId, TipWindowMode mode)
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

            // Browse mode puts the tips this account has not seen yet first.
            BlackthornWebSocket.PushOpenWindow(token, dto, extraData: new
            {
                dto.TipID,
                Mode = mode == TipWindowMode.Single ? "single" : "browse",
                SeenTipIDs = mode == TipWindowMode.Browse ? TipService.GetSeen(player.Client.Account) : System.Array.Empty<int>(),
            });
        }
    }
}
