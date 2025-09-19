using System;
using System.Threading.Tasks;
using DOL.GS.PacketHandler;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.ServerProperties;
using JNogueira.Discord.Webhook.Client;

namespace DOL.GS.Scripts.discord
{
    public static class WebhookMessage
    {
        public static void SendMessage(String webhookId, String message, String userName = "Server Bot", string avatar = null)
        {
            avatar ??= string.Empty;
            var client = new DiscordWebhookClient(webhookId);
            var content = message;
            var msg = new DiscordMessage(
                content,
                username: userName,
                avatarUrl: avatar,
                tts: false
            );
            var done = client.SendToDiscord(msg);  
           
        }
        public static void SendEmbeddedMessage(String webhookId, String message)
        {
            //TODO: Possibly implement this to have all other discord messages delegate through something like this
        }
        
        public static void LogChatMessage(GamePlayer player, eChatType chatType, String message)
        {
            // Format message
            String formattedMessage = string.Empty;
            switch (chatType)
            {
                case eChatType.CT_Broadcast:
                    formattedMessage = "**[REGION - " + player.CurrentZone.Description + "] ";
                    break;
                case eChatType.CT_Help:
                    formattedMessage = "**[HELP] ";
                    break;
                case eChatType.CT_Advise:
                    formattedMessage = "**[ADVICE] ";
                    break;
                case eChatType.CT_LFG:
                    formattedMessage = "**[LFG] (" + player.CharacterClass.Name + " " + player.Level + ") ";
                    break;
                case eChatType.CT_Trade:
                    formattedMessage = "**[TRADE] ";
                    break;
                default:
                    formattedMessage = "**[UNKNOWN] ";
                    break;
            }
            
            // Add Discord username if available
            string playerName = player.Name;
            if (player is BTPlayer btPlayer && btPlayer.AccountSettings != null && !string.IsNullOrEmpty(btPlayer.AccountSettings.DiscordUsername))
            {
             //   playerName += $" ({btPlayer.AccountSettings.DiscordUsername})";
            }
            
            formattedMessage += playerName + ":** " + message;

            string avatar;
            
            
            // Send to Discord
            switch (player.Realm)
            {
                case eRealm.Albion:
                    if (!string.IsNullOrEmpty(Properties.DISCORD_ALBCHAT_WEBHOOK_ID))
                    {
                        avatar = string.Empty;
                        SendMessage(Properties.DISCORD_ALBCHAT_WEBHOOK_ID,formattedMessage, avatar: avatar);
                    }
                    break;
                case eRealm.Hibernia:
                    if (!string.IsNullOrEmpty(Properties.DISCORD_HIBCHAT_WEBHOOK_ID))
                    {
                        avatar = string.Empty;
                        SendMessage(Properties.DISCORD_HIBCHAT_WEBHOOK_ID,formattedMessage, avatar: avatar);
                    }
                    break;
                case eRealm.Midgard:
                    if (!string.IsNullOrEmpty(Properties.DISCORD_MIDCHAT_WEBHOOK_ID))
                    {
                        avatar = string.Empty;
                        SendMessage(Properties.DISCORD_MIDCHAT_WEBHOOK_ID,formattedMessage, avatar: avatar);
                    }
                    break;
            }

        }
        public static async Task LogDebug(string message)
        {
            string avatar = string.Empty;
            var discordWebhook = new DiscordWebhook(Properties.DISCORD_BLACKTHORN_ERRORS_WEBHOOK);

            var embeds = new[]
            {
                new Embed
                {
                    title = "Debug",
                    description = message
                }
             };

            await discordWebhook.SendMessageAsync("", embeds);
        }
        public static async Task LogError(string message)
        {
            string avatar = string.Empty;
            var discordWebhook = new DiscordWebhook(Properties.DISCORD_BLACKTHORN_ERRORS_WEBHOOK);

            var embeds = new[]
            {
                new Embed
                {
                    title = "Error",
                    description = message
                }
             };

            await discordWebhook.SendMessageAsync("", embeds);
        }
    }
}