using BlackthornLauncher;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using System;
using System.Text.RegularExpressions;

namespace DOL.GS.API.Realtime
{
    public static class LauncherChatBridge
    {
        private const int MaxMessageLength = 255;
        private static readonly Regex PlayerMessageRegex = new Regex(
            "^(?:\\[(?<channel>[^\\]]+)\\]\\s*)?(?<from>[A-Za-z][A-Za-z'\\-]{1,23})(?:\\s+sends,|:)\\s*\"(?<message>.*)\"$",
            RegexOptions.Compiled);
        private static readonly Regex ItemLinkRegex = new Regex(
            "\\[item:[^:\\]]+:(?<name>[^\\]]+)\\]",
            RegexOptions.Compiled);

        // BTChat is intentionally gated until we have real performance data for launcher/game chat relay traffic.
        private static bool IsEnabled => Properties.ENABLE_BTCHAT;

        public static bool SendFromLauncher(string token, LauncherChatSendRequest request, out string error)
        {
            error = string.Empty;

            if (!IsEnabled)
            {
                error = "btchat disabled";
                return false;
            }

            if (request == null || string.IsNullOrWhiteSpace(request.Message))
            {
                error = "message required";
                return false;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(token);
            if (player?.Client == null)
            {
                error = "no player found";
                return false;
            }

            string text = ExpandLocationLinks(player, request.Message.Trim());
            if (text.Length > MaxMessageLength)
            {
                text = text.Substring(0, MaxMessageLength);
            }

            string command = text.StartsWith("/", StringComparison.Ordinal)
                ? "&" + text.Substring(1)
                : BuildChannelCommand(request.Channel, text);

            if (string.IsNullOrWhiteSpace(command))
            {
                error = "message required";
                return false;
            }

            if (!ScriptMgr.HandleCommand(player.Client, command))
            {
                error = $"No such command ({command.Replace("&", "/")})";
                player.Out.SendMessage(error, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            return true;
        }

        public static void NotifyDelivered(GameClient client, string message, eChatType type, eChatLoc loc)
        {
            if (!IsEnabled)
            {
                return;
            }

            if (client?.Account == null || string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            string token = BlackthornWebSocket.GetClientToken(client);
            if (string.IsNullOrWhiteSpace(token) || !LauncherSignalRNotifier.HasOpenWindowForToken(token, "Chat"))
            {
                return;
            }

            LauncherChatMessage delivered = BuildDeliveredMessage(client.Player as BTPlayer, message, type, loc);
            _ = LauncherSignalRNotifier.NotifyChatMessageAsync(token, delivered);
        }

        public static string StripLauncherOnlyMarkup(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return message;
            }

            return ItemLinkRegex.Replace(message, match => match.Groups["name"].Value);
        }

        private static string BuildChannelCommand(string channel, string message)
        {
            switch ((channel ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "group":
                    return "&g " + message;
                case "guild":
                    return "&gu " + message;
                case "alliance":
                    return "&as " + message;
                case "trade":
                    return "&trade " + message;
                case "say":
                default:
                    return "&say " + message;
            }
        }

        private static LauncherChatMessage BuildDeliveredMessage(BTPlayer recipient, string message, eChatType type, eChatLoc loc)
        {
            string cleanMessage = StripLocationPrefix(message);
            Match match = PlayerMessageRegex.Match(cleanMessage);

            return new LauncherChatMessage
            {
                Channel = MapChannel(type, cleanMessage),
                From = match.Success ? match.Groups["from"].Value : null,
                Message = match.Success ? match.Groups["message"].Value : cleanMessage,
                Raw = cleanMessage,
                Recipient = recipient?.Name,
                ChatType = type.ToString(),
                ChatLocation = loc.ToString(),
                CanPin = CanRecipientPin(recipient, type),
                Timestamp = DateTimeOffset.UtcNow,
            };
        }

        private static bool CanRecipientPin(BTPlayer recipient, eChatType type)
        {
            if (recipient == null)
            {
                return false;
            }

            if (type == eChatType.CT_Group)
            {
                return recipient.Group?.Leader == recipient;
            }

            if (type == eChatType.CT_Guild || type == eChatType.CT_Officer)
            {
                return recipient.Guild?.HasRank(recipient, DOL.GS.Guild.eRank.Leader) == true;
            }

            return false;
        }

        private static string StripLocationPrefix(string message)
        {
            if (message.StartsWith("@@", StringComparison.Ordinal) || message.StartsWith("##", StringComparison.Ordinal))
            {
                return message.Substring(2);
            }

            return message;
        }

        private static string MapChannel(eChatType type, string message)
        {
            switch (type)
            {
                case eChatType.CT_Group:
                    return "Group";
                case eChatType.CT_Guild:
                    return "Guild";
                case eChatType.CT_Alliance:
                    return "Alliance";
                case eChatType.CT_Trade:
                case eChatType.CT_Broadcast:
                case eChatType.CT_LookingForGroup:
                    return "Trade";
                case eChatType.CT_Send:
                    return "Tell";
                case eChatType.CT_System:
                case eChatType.CT_Important:
                case eChatType.CT_Staff:
                    return "System";
                default:
                    if (message.StartsWith("[Guild]", StringComparison.OrdinalIgnoreCase))
                    {
                        return "Guild";
                    }

                    if (message.StartsWith("[Alliance]", StringComparison.OrdinalIgnoreCase))
                    {
                        return "Alliance";
                    }

                    if (message.StartsWith("[Loyalist]", StringComparison.OrdinalIgnoreCase))
                    {
                        return "Loyalist";
                    }

                    if (message.StartsWith("[Party]", StringComparison.OrdinalIgnoreCase))
                    {
                        return "Group";
                    }

                    return "Say";
            }
        }

        private static string ExpandLocationLinks(BTPlayer player, string text)
        {
            if (player?.CurrentZone == null || string.IsNullOrWhiteSpace(text))
            {
                return text;
            }

            if (!text.Contains("[location]", StringComparison.OrdinalIgnoreCase) &&
                !text.Contains("[here]", StringComparison.OrdinalIgnoreCase))
            {
                return text;
            }

            int x = player.X - player.CurrentZone.XOffset;
            int y = player.Y - player.CurrentZone.YOffset;
            int z = player.Z;
            string zoneName = Uri.EscapeDataString(player.CurrentZone.Description ?? $"Zone {player.CurrentZone.ID}");
            string link = $"[location:{player.CurrentZone.ID}:{x}:{y}:{z}:{zoneName}]";

            text = Regex.Replace(text, "\\[location\\]", link, RegexOptions.IgnoreCase);
            text = Regex.Replace(text, "\\[here\\]", link, RegexOptions.IgnoreCase);
            return text;
        }
    }

    public sealed class LauncherChatSendRequest
    {
        public string Channel { get; set; }
        public string Message { get; set; }
    }

    public sealed class LauncherChatMessage
    {
        public string Channel { get; set; }
        public string From { get; set; }
        public string Message { get; set; }
        public string Raw { get; set; }
        public string Recipient { get; set; }
        public string ChatType { get; set; }
        public string ChatLocation { get; set; }
        public bool CanPin { get; set; }
        public DateTimeOffset Timestamp { get; set; }
    }
}
