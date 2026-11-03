using BlackthornLauncher;
using DOL.GS.PacketHandler;
using System;

namespace DOL.GS.API.Realtime
{
    public static class CommandCenterBridge
    {
        private const string CaptureUntilProperty = "bt_command_center_capture_until";
        private const int CaptureMilliseconds = 500;

        public static bool SendCommand(string token, string command, out string error)
        {
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(command))
            {
                error = "command required";
                return false;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(token);
            if (player?.Client == null)
            {
                error = "no player found";
                return false;
            }

            string normalized = command.Trim();
            if (normalized.StartsWith("/", StringComparison.Ordinal))
            {
                normalized = "&" + normalized.Substring(1);
            }

            if (!normalized.StartsWith("&", StringComparison.Ordinal))
            {
                normalized = "&" + normalized;
            }

            StartCapture(player);

            if (!ScriptMgr.HandleCommand(player.Client, normalized))
            {
                error = $"No such command ({normalized.Replace("&", "/")})";
                player.Out.SendMessage(error, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            return true;
        }

        public static void StartCapture(GamePlayer player)
        {
            player?.TempProperties.SetProperty(
                CaptureUntilProperty,
                DateTimeOffset.UtcNow.AddMilliseconds(CaptureMilliseconds).ToUnixTimeMilliseconds());
        }

        public static void NotifyDelivered(GameClient client, string message, eChatType type, eChatLoc loc)
        {
            if (client?.Player == null || string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            long captureUntil = client.Player.TempProperties.GetProperty<long>(CaptureUntilProperty);
            if (captureUntil <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            {
                client.Player.TempProperties.RemoveProperty(CaptureUntilProperty);
                return;
            }

            string token = BlackthornWebSocket.GetClientToken(client);
            if (string.IsNullOrWhiteSpace(token))
            {
                return;
            }

            _ = LauncherSignalRNotifier.NotifyCommandCenterMessageAsync(token, new CommandCenterMessage
            {
                Message = LauncherChatBridge.StripLauncherOnlyMarkup(StripLocationPrefix(message)),
                Raw = message,
                ChatType = type.ToString(),
                ChatLocation = loc.ToString(),
                Severity = MapSeverity(type),
                Timestamp = DateTimeOffset.UtcNow,
            });
        }

        private static string StripLocationPrefix(string message)
        {
            if (message.StartsWith("@@", StringComparison.Ordinal) || message.StartsWith("##", StringComparison.Ordinal))
            {
                return message.Substring(2);
            }

            return message;
        }

        private static string MapSeverity(eChatType type)
        {
            switch (type)
            {
                case eChatType.CT_Important:
                case eChatType.CT_SpellResisted:
                    return "warning";
                case eChatType.CT_Staff:
                    return "error";
                default:
                    return "info";
            }
        }
    }
}
