using System;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Services
{
    public static class GuildApplicationNotificationService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void NotifyGuildOfApplication(DbGuildFinderListing listing, DbGuildFinderApplication application)
        {
            if (listing == null || application == null)
            {
                return;
            }

            try
            {
                var guild = GuildMgr.GetGuildByGuildID(listing.GuildId);
                string guildName = guild?.Name ?? listing.GuildName;
                string message = $"[Guild] {application.CharacterName} has applied to join {guildName}. Review applications in the Guild Finder.";

                if (guild != null)
                {
                    foreach (GamePlayer player in guild.GetListOfOnlineMembers())
                    {
                        if (guild.HasRank(player, Guild.eRank.Leader) || guild.HasRank(player, Guild.eRank.Invite))
                        {
                            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                }

                var leaderCharacter = GameServer.Database.FindObjectByKey<DbCoreCharacter>(listing.LeaderCharacterId);
                if (leaderCharacter == null)
                {
                    return;
                }

                var accountSettings = GameServer.Database.FindObjectByKey<DBAccountSettings>(leaderCharacter.AccountName);
                if (accountSettings != null && !string.IsNullOrEmpty(accountSettings.DiscordID))
                {
                    _ = Task.Run(async () =>
                    {
                        await DiscordGatewayService.SendDirectMessage(accountSettings.DiscordID, message);
                    });
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error notifying guild of finder application: {ex.Message}", ex);
            }
        }
    }
}
