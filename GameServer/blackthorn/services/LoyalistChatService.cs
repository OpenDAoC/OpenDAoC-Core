using System.Collections.Generic;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>Realm oath announcements and ordinary chat share the same cached membership.</summary>
    public static class LoyalistChatService
    {
        public static void AnnouncePledge(string accountName, eRealm realm)
        {
            GamePlayer player = RealmStandingService.FindOnlinePlayer(accountName);
            if (player == null || player.Realm != realm)
                return;

            AnnouncePledge(player, realm, ClientService.Instance.GetPlayers());
        }

        public static int SendToMembers(GamePlayer sender, string message, bool respectIgnore)
        {
            return SendToMembers(sender, message, respectIgnore, ClientService.Instance.GetPlayers());
        }

        internal static void AnnouncePledge(GamePlayer player, eRealm realm, IEnumerable<GamePlayer> members)
        {
            if (player == null || player.Realm != realm)
                return;

            SendToMembers(player,
                $"[Loyalist] {player.Name} has pledged allegiance to {GlobalConstants.RealmToName(realm)}!",
                respectIgnore: false, members);
        }

        internal static int SendToMembers(GamePlayer sender, string message, bool respectIgnore, IEnumerable<GamePlayer> members)
        {
            if (sender?.Client?.Account == null ||
                !RealmStandingBonusMgr.IsEligibleFor(sender, EStandingBonus.StandingChannel, out _))
                return 0;

            // Echo explicitly so the newly sworn player sees the announcement, even if they
            // are not yet present in the enumeration of other connected players.
            sender.Out.SendMessage(message, eChatType.CT_Chat, eChatLoc.CL_ChatWindow);
            int listeners = 1;
            foreach (GamePlayer player in members)
            {
                if (player?.Client?.Account == null || ReferenceEquals(player, sender) || player.Realm != sender.Realm)
                    continue;

                if (respectIgnore && player.IsIgnoring(sender))
                    continue;

                if (!RealmStandingBonusMgr.IsEligibleFor(player, EStandingBonus.StandingChannel, out _))
                    continue;

                player.Out.SendMessage(message, eChatType.CT_Chat, eChatLoc.CL_ChatWindow);
                listeners++;
            }
            return listeners;
        }
    }
}
