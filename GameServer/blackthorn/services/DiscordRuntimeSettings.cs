namespace DOL.GS.Services
{
    public static class DiscordRuntimeSettings
    {
        public static bool NotificationsEnabled =>
            GameServer.Instance?.Configuration?.DiscordNotificationsEnabled ?? false;
    }
}
