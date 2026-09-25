using System;
using System.Collections.Generic;
using System.Threading;
using DOL.GS.PacketHandler;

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
    ///
    /// A holder credited with a scout post capture may also read that post's scouting report once
    /// from anywhere in its zone, through a spell on the realm standing line, for as long as the post
    /// stays held from that same capture. An oath makes the spell instant.
    /// </summary>
    public static class BannerlordPolicy
    {
        /// <summary>How long the region broadcast and the map marker are held back, in milliseconds.</summary>
        public const int AnnouncementDelayMilliseconds = 10 * 1000;

        /// <summary>The share taken off a scout post's capture time for a sworn holder's group.</summary>
        public const double SwornCaptureSpeedBonus = 0.50;

        /// <summary>The scout report spell with a cast time, for a holder who is not sworn.</summary>
        public const int ScoutReportSpellId = 3200004;

        /// <summary>The instant scout report spell, which takes the other's place once sworn.</summary>
        public const int SwornScoutReportSpellId = 3200005;

        /// <summary>One capture a holder may still read the scouting report of from afar.</summary>
        public sealed class ScoutClaim
        {
            public ScoutClaim(GameScoutingPost post, int generation)
            {
                Post = post;
                Generation = generation;
            }

            public GameScoutingPost Post { get; }
            public int Generation { get; }
        }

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

        public static int GetScoutReportSpellId(GamePlayer player)
        {
            return RealmStandingBonusMgr.IsSwornToCurrentRealm(player) ? SwornScoutReportSpellId : ScoutReportSpellId;
        }

        /// <summary>
        /// Hands every holder credited with a capture the one remote report it is worth, replacing
        /// whatever earlier capture they were still holding one for.
        /// </summary>
        public static void GrantScoutCharges(IReadOnlyList<GamePlayer> participants, GameScoutingPost post, int generation)
        {
            if (participants == null || post == null)
                return;

            for (int index = 0; index < participants.Count; index++)
            {
                if (participants[index] is not BTPlayer holder || !HasBonus(holder))
                    continue;

                Volatile.Write(ref holder.BannerlordScoutClaim, new ScoutClaim(post, generation));
                holder.Out.SendMessage($"As Bannerlord, you may call on {post.PostName} for one scouting report from anywhere in this zone while it stays in your realm's hands.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>Whether the player could read their claimed post's report right now, without using it.</summary>
        public static bool CanUseScoutCharge(GamePlayer player, out string reason)
        {
            return TryGetUsableClaim(player, out _, out _, out reason);
        }

        /// <summary>
        /// Uses the player's claim if it is still good. Only one caller can ever take a given claim,
        /// so a report cast landing beside a new capture cannot read twice from one.
        /// </summary>
        public static bool TryUseScoutCharge(GamePlayer player, out string reason)
        {
            if (!TryGetUsableClaim(player, out BTPlayer holder, out ScoutClaim claim, out reason))
                return false;

            if (Interlocked.CompareExchange(ref holder.BannerlordScoutClaim, null, claim) == claim)
                return true;

            reason = "You have no captured scouting post to call on.";
            return false;
        }

        private static bool TryGetUsableClaim(GamePlayer player, out BTPlayer holder, out ScoutClaim claim, out string reason)
        {
            holder = player as BTPlayer;
            claim = null;
            reason = null;

            if (holder == null || !HasBonus(holder))
            {
                reason = "Your realm standing does not let you call on a scouting post.";
                return false;
            }

            claim = Volatile.Read(ref holder.BannerlordScoutClaim);

            if (claim == null)
            {
                reason = "You have no captured scouting post to call on.";
                return false;
            }

            GameScoutingPost post = claim.Post;

            // The generation only ever rises and a post can only come back to a realm by being
            // captured, so a claim that fails here can never be good again and is dropped.
            if (post.ObjectState is not GameObject.eObjectState.Active
                || post.Realm != holder.Realm
                || post.CaptureGeneration != claim.Generation)
            {
                Interlocked.CompareExchange(ref holder.BannerlordScoutClaim, null, claim);
                reason = $"{post.PostName} is no longer held from your capture.";
                return false;
            }

            if (holder.CurrentRegionID != post.CurrentRegionID || holder.CurrentZone != post.CurrentZone)
            {
                reason = $"You must be in the same zone as {post.PostName} to call on it.";
                return false;
            }

            if (holder.IsStealthed)
            {
                reason = "You must leave stealth to receive a scouting report.";
                return false;
            }

            if (GameScoutingPost.IsScoutReportOnCooldown(holder, out int remainingSeconds))
            {
                reason = $"You must wait {remainingSeconds} more seconds before receiving another report.";
                return false;
            }

            return true;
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
