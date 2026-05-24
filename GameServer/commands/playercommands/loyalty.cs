using BlackthornLauncher;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands
{
    [Cmd(
        "&loyalty",
        ePrivLevel.Player,
        "Opens and manages Realm Loyalty.",
        "/loyalty - open the Realm Loyalty window",
        "/loyalty status - show current loyalty",
        "/loyalty declare - declare loyalty to your current realm",
        "/loyalty break - prepare to break loyalty",
        "/loyalty confirm - confirm breaking loyalty")]
    public class LoyaltyCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const string BreakConfirmationProperty = "RealmLoyaltyBreakPending";

        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            if (!Properties.ENABLE_REALM_LOYALTY)
            {
                client.Out.SendMessage("Realm loyalty is currently disabled.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (IsSpammingCommand(client.Player, "loyalty"))
                return;

            if (args.Length == 1)
            {
                OpenWindow(client);
                return;
            }

            switch (args[1].ToLowerInvariant())
            {
                case "status":
                    SendStatus(client);
                    break;
                case "declare":
                    Declare(client);
                    break;
                case "break":
                    client.Player.TempProperties.SetProperty(BreakConfirmationProperty, true);
                    client.Out.SendMessage("Breaking loyalty removes your active loyalty perks. Use /loyalty confirm to continue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    break;
                case "confirm":
                    ConfirmBreak(client);
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private static void OpenWindow(GameClient client)
        {
            string token = BlackthornWebSocket.GetPlayerToken(client.Player);
            if (string.IsNullOrEmpty(token))
            {
                client.Out.SendMessage("Please reconnect using the Blackthorn Launcher to open Realm Loyalty.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            BlackthornWebSocket.PushOpenWindow(token, new WebSocketMessageDto_OpenWindow
            {
                WindowName = "Loyalty"
            });
        }

        private static void SendStatus(GameClient client)
        {
            RealmLoyaltyState state = RealmLoyaltyService.GetState(client);
            if (state.IsActive)
            {
                client.Out.SendMessage($"This account is loyal to {GlobalConstants.RealmToName((eRealm)state.Realm)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            client.Out.SendMessage(state.DeclareBlockedReason ?? "This account has no active realm loyalty.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void Declare(GameClient client)
        {
            RealmLoyaltyActionResult result = RealmLoyaltyService.Declare(client);
            client.Out.SendMessage(result.Message, result.Success ? eChatType.CT_Important : eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void ConfirmBreak(GameClient client)
        {
            bool pending = client.Player.TempProperties.GetProperty<bool>(BreakConfirmationProperty);
            if (!pending)
            {
                client.Out.SendMessage("Use /loyalty break first if you want to break loyalty.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            client.Player.TempProperties.RemoveProperty(BreakConfirmationProperty);
            RealmLoyaltyActionResult result = RealmLoyaltyService.Break(client);
            client.Out.SendMessage(result.Message, result.Success ? eChatType.CT_Important : eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
