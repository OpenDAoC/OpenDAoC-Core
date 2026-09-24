using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// The <see cref="EStandingBonus.Bannerlord"/> realm standing bonus: a holder takes a scout post
    /// or a supply camp quietly, and takes a scout post quickly.
    ///
    /// The quiet half needs no oath. Everything the capture changes still happens the moment it
    /// happens, banner and buffs and standing alike, but the two announcements that reach players
    /// who are nowhere near it are held back, which buys the holder ten seconds before an enemy
    /// realm reads about it.
    ///
    /// The quick half is what an oath buys, and only a scout post has a capture time to halve: a
    /// supply camp is taken by killing its siege merchant rather than by holding ground. It reaches
    /// the whole group because the post's capture time already grows with the group's size, so a
    /// sworn holder is what makes bringing help worth the wait.
    /// </summary>
    public static class BannerlordPolicy
    {
        /// <summary>How long the region broadcast and the map marker are held back, in milliseconds.</summary>
        public const int AnnouncementDelayMilliseconds = 10 * 1000;

        /// <summary>The share taken off a scout post's capture time for a sworn holder's group.</summary>
        public const double SwornCaptureSpeedBonus = 0.50;

        public static bool HasBonus(GamePlayer player)
        {
            return player != null && RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.Bannerlord, value: out _);
        }

        /// <summary>
        /// Holds an announcement back for a capture by a holder, or makes it at once for everyone
        /// else. The announcement is written to read the objective when it fires rather than now,
        /// so a post that has already changed hands again in the meantime can decline to speak.
        /// </summary>
        public static void Announce(GamePlayer capturer, GameObject objective, Action announce)
        {
            if (announce == null)
                return;

            if (objective == null || !HasBonus(capturer))
            {
                announce();
                return;
            }

            new DelayedAnnouncementTimer(objective, announce).Start(AnnouncementDelayMilliseconds);
        }

        /// <summary>
        /// The capture time after the bonus, in whatever unit it was given in. A sworn holder in the
        /// group standing at the post halves it for everyone taking it; a capture time never falls
        /// below a single unit, so a rounding cannot make a post fall instantly.
        /// </summary>
        public static int ApplyToCaptureTime(GamePlayer capturer, GameScoutingPost post, int captureTime)
        {
            if (captureTime <= 0 || !HasSwornHolderPresent(capturer, post))
                return captureTime;

            return Math.Max(1, (int) Math.Round(captureTime * (1.0 - SwornCaptureSpeedBonus), MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// Whether anyone taking the post with this player is a holder sworn to the realm they are
        /// playing and is standing inside the capture radius. A solo capturer answers for himself,
        /// and a group member who is elsewhere lends nothing.
        /// </summary>
        public static bool HasSwornHolderPresent(GamePlayer capturer, GameScoutingPost post)
        {
            if (capturer == null || post == null)
                return false;

            if (IsSwornHolderAt(capturer, post))
                return true;

            Group group = capturer.Group;

            if (group == null)
                return false;

            List<GamePlayer> members = group.GetPlayersInTheGroup();

            for (int index = 0; index < members.Count; index++)
            {
                if (IsSwornHolderAt(members[index], post))
                    return true;
            }

            return false;
        }

        private static bool IsSwornHolderAt(GamePlayer player, GameScoutingPost post)
        {
            return player != null
                && player.IsAlive
                && player.ObjectState is GameObject.eObjectState.Active
                && post.IsPlayerInCaptureRadius(player)
                && RealmStandingBonusMgr.IsSwornToCurrentRealm(player)
                && HasBonus(player);
        }

        private sealed class DelayedAnnouncementTimer : ECSGameTimerWrapperBase
        {
            private readonly Action _announce;

            public DelayedAnnouncementTimer(GameObject owner, Action announce) : base(owner)
            {
                _announce = announce;
            }

            protected override int OnTick(ECSGameTimer timer)
            {
                _announce();
                return 0;
            }
        }
    }
}
