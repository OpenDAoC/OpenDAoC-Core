using System;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerTitles;

namespace DOL.GS
{
    /// <summary>
    /// Grants and revokes the titles that come with the <see cref="EStandingBonus.Title"/> realm
    /// standing bonus. The bonus only opens the titles; picking one stays with the player, so this
    /// never sets a title, only takes back one the player is no longer entitled to.
    ///
    /// <see cref="Sync"/> is called on login, after the account's standing has been read, and again
    /// whenever the standing changes underneath a player already in world, so a forsaken oath takes
    /// the title off at once rather than at the next relog.
    /// </summary>
    public static class RealmStandingTitles
    {
        /// <summary>
        /// Every title the bonus opens. Adding one is adding a <see cref="StandingTitle"/> subclass
        /// and naming it here.
        /// </summary>
        private static readonly Type[] TitleTypes = { typeof(StandingFaithTitle) };

        /// <summary>Whether the player's account holds the bonus in the realm they are playing.</summary>
        public static bool IsEligible(GamePlayer player)
        {
            return RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.Title, value: out _);
        }

        /// <summary>
        /// Brings the player's titles in line with the bonus they currently hold, taking back a
        /// title they have lost the standing for and putting back one they have earned again.
        /// </summary>
        public static void Sync(GamePlayer player)
        {
            if (player == null)
                return;

            bool eligible = IsEligible(player);

            for (int index = 0; index < TitleTypes.Length; index++)
            {
                Type type = TitleTypes[index];
                IPlayerTitle title = PlayerTitleMgr.GetTitleByTypeName(type.FullName);

                if (eligible)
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
                        $"Your title is no longer yours to wear. It needs the {RealmStandingCatalog.GetBonusName(EStandingBonus.Title)} realm standing bonus.",
                        eChatType.CT_System,
                        eChatLoc.CL_SystemWindow);
                }
            }
        }
    }
}
