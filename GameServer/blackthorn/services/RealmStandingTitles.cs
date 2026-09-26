using System;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerTitles;

namespace DOL.GS
{
    /// <summary>
    /// Grants and revokes the titles an oath opens. Swearing carries one on its own, and the ranks
    /// above it open the rest, so a title says both that the player committed to a realm and how
    /// far they have carried it. Opening a title is all this does; picking one stays with the
    /// player, so this never sets a title, only takes back one they are no longer entitled to.
    ///
    /// <see cref="Sync"/> is called on login, after the account's standing has been read, and again
    /// whenever the standing changes underneath a player already in world, so a forsaken oath takes
    /// the titles off at once rather than at the next relog.
    /// </summary>
    public static class RealmStandingTitles
    {
        /// <summary>
        /// Every title an oath opens, with the rank it opens at. Adding one is adding a
        /// <see cref="StandingTitle"/> subclass and naming it here.
        /// </summary>
        private static readonly (Type Type, int MinimumRank)[] Titles =
        {
            (typeof(StandingOathswornTitle), 0),
            (typeof(StandingPrideTitle), 5),
            (typeof(StandingSovereignTitle), 8)
        };

        /// <summary>
        /// Whether the player is sworn to the realm they are playing and holds at least the given
        /// rank there. The oath is checked on its own rather than through the bonus table, because
        /// the lowest title is the oath itself and carries no rank behind it.
        /// </summary>
        public static bool IsEligible(GamePlayer player, int minimumRank)
        {
            if (player is not BTPlayer btPlayer)
                return false;

            RealmStandingState state = btPlayer.RealmStanding;

            if (state == null || !RealmStandingService.IsEnabled)
                return false;

            int realm = (int)player.Realm;

            if (state.SwornRealm != realm)
                return false;

            return state.GetRank(realm) >= minimumRank;
        }

        /// <summary>
        /// Brings the player's titles in line with the standing they currently hold, taking back
        /// any they have lost the oath or the rank for and putting back the ones they have earned.
        /// </summary>
        public static void Sync(GamePlayer player)
        {
            if (player == null)
                return;

            for (int index = 0; index < Titles.Length; index++)
            {
                (Type type, int minimumRank) = Titles[index];
                IPlayerTitle title = PlayerTitleMgr.GetTitleByTypeName(type.FullName);

                if (IsEligible(player, minimumRank))
                {
                    if (title != null)
                        player.AddTitle(title);

                    continue;
                }

                // The title can be worn without being in the list. HandleTitles restores whatever
                // the character row names regardless of suitability, and it runs before standing is
                // loaded, so on login a lost title is worn but absent. Read the row, not the list.
                bool worn = (title != null && player.CurrentTitle == title)
                    || string.Equals(player.DBCharacter?.CurrentTitleType, type.FullName, StringComparison.Ordinal);

                if (title != null)
                    player.RemoveTitle(title);

                if (!worn)
                    continue;

                // RemoveTitle clears a worn title, but only one it was actually holding.
                if (player.CurrentTitle != PlayerTitleMgr.ClearTitle)
                    player.CurrentTitle = PlayerTitleMgr.ClearTitle;

                if (player.ObjectState is GameObject.eObjectState.Active)
                {
                    player.Out.SendMessage(
                        BuildLostMessage(minimumRank),
                        eChatType.CT_System,
                        eChatLoc.CL_SystemWindow);
                }
            }
        }

        /// <summary>Names what the player would have to hold to wear the title again.</summary>
        private static string BuildLostMessage(int minimumRank)
        {
            return minimumRank <= 0
                ? "Your title is no longer yours to wear. It needs an oath sworn to this realm."
                : $"Your title is no longer yours to wear. It needs an oath sworn to this realm and realm standing rank {minimumRank} there.";
        }
    }
}
