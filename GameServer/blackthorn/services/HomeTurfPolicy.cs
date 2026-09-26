using Blackthorn.GS;

namespace DOL.GS
{
    /// <summary>
    /// The <see cref="EStandingBonus.HomeTurf"/> realm standing bonus: the realm's own settlements
    /// treat the holder as one of their own. They log out instantly anywhere a town or a capital
    /// counts as home, the rested pool fills faster for the time they spend logged out there, and
    /// the realm's teleporters carry them for nothing.
    ///
    /// Instant logout in a capital used to be everyone's, and is now what this bonus opens.
    ///
    /// "Home" is a capital region, or anywhere close enough to a town's influence controller to
    /// count as being in that town, which is the same test the crafting and merchant systems make.
    /// </summary>
    public static class HomeTurfPolicy
    {
        /// <summary>
        /// Whether the player is standing somewhere the bonus counts as home. Finding the town walks
        /// a region's cached controllers, so this is asked once at a decision rather than per tick.
        /// </summary>
        public static bool IsOnHomeTurf(GamePlayer player)
        {
            if (player == null)
                return false;

            if (player.CurrentRegion?.IsCapitalCity == true)
                return true;

            return QuestGenTimer.FindTownInfluenceController(player.CurrentRegionID, player.X, player.Y, player.Z) != null;
        }

        /// <summary>Whether the player may quit without waiting, which needs the bonus and the place.</summary>
        public static bool AllowsInstantQuit(GamePlayer player)
        {
            return HasBonus(player) && IsOnHomeTurf(player);
        }

        /// <summary>Whether the realm's teleporters carry this player for nothing.</summary>
        public static bool HasFreeTeleports(GamePlayer player)
        {
            return HasBonus(player);
        }

        /// <summary>
        /// What the rested pool fills at for this player, where 1.0 is the ordinary rate. The faster
        /// rate is only paid for time spent logged out on home turf, so this is asked where the
        /// player stands as they log back in, which is where they left off.
        /// </summary>
        public static double GetRestedFillRate(GamePlayer player)
        {
            if (!RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.HomeTurf, value: out double held))
                return RealmStandingBonusMgr.NoBonus;

            return IsOnHomeTurf(player) ? held : RealmStandingBonusMgr.NoBonus;
        }

        private static bool HasBonus(GamePlayer player)
        {
            return RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.HomeTurf, value: out _);
        }
    }
}
