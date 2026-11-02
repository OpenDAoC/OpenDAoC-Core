using System.Text.RegularExpressions;
using BlackthornLauncher;

namespace DOL.GS.Services
{
    public static class DiscordInviteService
    {
        private static readonly Regex InviteCodeRegex = new("^[A-Za-z0-9_-]{2,64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static bool TryBuildInviteUrl(string discordId, out string inviteUrl)
        {
            inviteUrl = null;
            string value = discordId?.Trim();
            if (string.IsNullOrEmpty(value) || !InviteCodeRegex.IsMatch(value))
                return false;

            inviteUrl = $"https://discord.gg/{value}";
            return true;
        }

        public static bool TryOpenInvite(GamePlayer player, string discordId, out string error)
        {
            error = null;
            if (player == null || !TryBuildInviteUrl(discordId, out string inviteUrl))
            {
                error = "The Discord invite is invalid.";
                return false;
            }

            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token) || !BlackthornWebSocket.HasActiveLauncherConnection(token))
            {
                error = "Please reconnect using the Blackthorn Launcher to open Discord.";
                return false;
            }

            BlackthornWebSocket.PushOpenLink(token, inviteUrl);
            return true;
        }
    }
}
