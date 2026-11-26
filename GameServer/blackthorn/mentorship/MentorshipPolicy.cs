using System;

namespace DOL.GS.Mentorship
{
    /// <summary>
    /// The numbers behind downlevel mentorship gold, kept free of game objects so they can be tested.
    /// All rates are gold per hour. <see cref="MentorshipSettings.FromProperties"/> reads the live values.
    /// </summary>
    public sealed class MentorshipSettings
    {
        public bool Enabled { get; init; } = true;
        public double GapMinGoldPerHour { get; init; } = 250;
        public double GapMaxGoldPerHour { get; init; } = 1000;
        public int MinGap { get; init; } = 10;
        public int FullGap { get; init; } = 40;
        public double GapCurve { get; init; } = 1;
        public double RealmRankBonusPercent { get; init; } = 40;
        public int RealmRankSpan { get; init; } = 10;
        public double StandingBonusPercent { get; init; } = 60;
        public double GroupExponent { get; init; } = 0.5;
        public int MenteeLevelTolerance { get; init; } = 2;
        public bool RequireActivity { get; init; } = true;
        public int ActivityGraceMinutes { get; init; } = 8;
        public int IdleGraceMinutes { get; init; } = 5;
        public int TravelCreditMinutes { get; init; } = 3;
        public int TravelCapMinutes { get; init; } = 15;
        public int AreaRevisitMinutes { get; init; } = 30;
        public int PayoutMinutes { get; init; } = 5;
        public int PauseNoticeMinutes { get; init; } = 2;
        public int DailyCapMinutes { get; init; } = 240;
        public int PairTaperStartMinutes { get; init; } = 600;
        public int PairTaperEndMinutes { get; init; } = 1200;
        public double PairTaperPercent { get; init; } = 50;
        public bool BlockSharedIp { get; init; } = true;
        public bool BlockSharedDevice { get; init; } = true;
        public int MacroPauseMinutes { get; init; } = 60;
        public int MenteeRange { get; init; } = 5000;
        public int TravelTogetherRange { get; init; } = 2500;

        public static MentorshipSettings FromProperties() => new()
        {
            Enabled = ServerProperties.Properties.MENTORSHIP_ENABLED,
            GapMinGoldPerHour = ServerProperties.Properties.MENTORSHIP_GAP_MIN_GOLD_PER_HOUR,
            GapMaxGoldPerHour = ServerProperties.Properties.MENTORSHIP_GAP_MAX_GOLD_PER_HOUR,
            MinGap = ServerProperties.Properties.MENTORSHIP_MIN_GAP,
            FullGap = ServerProperties.Properties.MENTORSHIP_FULL_GAP,
            GapCurve = ServerProperties.Properties.MENTORSHIP_GAP_CURVE,
            RealmRankBonusPercent = ServerProperties.Properties.MENTORSHIP_RR_BONUS_PERCENT,
            RealmRankSpan = ServerProperties.Properties.MENTORSHIP_RR_SPAN,
            StandingBonusPercent = ServerProperties.Properties.MENTORSHIP_STANDING_BONUS_PERCENT,
            GroupExponent = ServerProperties.Properties.MENTORSHIP_GROUP_EXPONENT,
            MenteeLevelTolerance = ServerProperties.Properties.MENTORSHIP_MENTEE_LEVEL_TOLERANCE,
            RequireActivity = ServerProperties.Properties.MENTORSHIP_REQUIRE_ACTIVITY,
            ActivityGraceMinutes = ServerProperties.Properties.MENTORSHIP_ACTIVITY_GRACE_MINUTES,
            IdleGraceMinutes = ServerProperties.Properties.MENTORSHIP_IDLE_GRACE_MINUTES,
            TravelCreditMinutes = ServerProperties.Properties.MENTORSHIP_TRAVEL_CREDIT_MINUTES,
            TravelCapMinutes = ServerProperties.Properties.MENTORSHIP_TRAVEL_CAP_MINUTES,
            AreaRevisitMinutes = ServerProperties.Properties.MENTORSHIP_AREA_REVISIT_MINUTES,
            PayoutMinutes = ServerProperties.Properties.MENTORSHIP_PAYOUT_MINUTES,
            PauseNoticeMinutes = ServerProperties.Properties.MENTORSHIP_PAUSE_NOTICE_MINUTES,
            DailyCapMinutes = ServerProperties.Properties.MENTORSHIP_DAILY_CAP_MINUTES,
            PairTaperStartMinutes = ServerProperties.Properties.MENTORSHIP_PAIR_TAPER_START_MINUTES,
            PairTaperEndMinutes = ServerProperties.Properties.MENTORSHIP_PAIR_TAPER_END_MINUTES,
            PairTaperPercent = ServerProperties.Properties.MENTORSHIP_PAIR_TAPER_PERCENT,
            BlockSharedIp = ServerProperties.Properties.MENTORSHIP_BLOCK_SHARED_IP,
            BlockSharedDevice = ServerProperties.Properties.MENTORSHIP_BLOCK_SHARED_DEVICE,
            MacroPauseMinutes = ServerProperties.Properties.MENTORSHIP_MACRO_PAUSE_MINUTES,
        };
    }

    public static class MentorshipPolicy
    {
        public const long CopperPerGold = 100 * 100;

        /// <summary>Realm rank as players say it: RR1 at 0 realm levels, RR5 at RR5L0 (40).</summary>
        public static int RealmRank(int realmLevel) => Math.Max(0, realmLevel) / 10 + 1;

        /// <summary>The level gap part of the rate, or 0 below the minimum gap.</summary>
        public static double GapRate(int gap, MentorshipSettings s)
        {
            if (gap < s.MinGap)
                return 0;

            double span = Math.Max(1, s.FullGap - s.MinGap);
            double t = Math.Clamp((gap - s.MinGap) / span, 0, 1);
            t = Math.Pow(t, Math.Max(0.01, s.GapCurve));
            return s.GapMinGoldPerHour + (s.GapMaxGoldPerHour - s.GapMinGoldPerHour) * t;
        }

        /// <summary>Realm rank and standing multiply the gap rate: 1 at RR1 and rank 1, up to 1 + both bonuses.</summary>
        public static double Multiplier(int realmRank, int standingRank, MentorshipSettings s)
        {
            double rr = Math.Clamp((realmRank - 1) / (double) Math.Max(1, s.RealmRankSpan), 0, 1);
            double standing = Math.Clamp((standingRank - 1) / 7.0, 0, 1);
            return 1 + s.RealmRankBonusPercent / 100 * rr + s.StandingBonusPercent / 100 * standing;
        }

        /// <summary>A single mentor's gold per hour before group sharing, the daily cap and the pair taper.</summary>
        public static double FullRate(int gap, int realmRank, int standingRank, MentorshipSettings s) =>
            GapRate(gap, s) * Multiplier(realmRank, standingRank, s);

        /// <summary>
        /// Each of n mentors in a group gets 1 / n^k of full pay, so the group earns n^(1-k): pay per mentor
        /// falls gradually and the group's total keeps rising, with no best group size.
        /// </summary>
        public static double GroupFactor(int mentors, MentorshipSettings s) =>
            Math.Pow(Math.Max(1, mentors), -Math.Clamp(s.GroupExponent, 0, 1));

        /// <summary>Full pay until the pair has played the start minutes in a week, then the taper rate, then nothing.</summary>
        public static double PairFactor(int pairMinutesThisWeek, MentorshipSettings s)
        {
            if (s.PairTaperEndMinutes > 0 && pairMinutesThisWeek >= s.PairTaperEndMinutes)
                return 0;

            if (s.PairTaperStartMinutes > 0 && pairMinutesThisWeek >= s.PairTaperStartMinutes)
                return Math.Clamp(s.PairTaperPercent / 100, 0, 1);

            return 1;
        }

        public static bool DailyCapReached(int minutesToday, MentorshipSettings s) =>
            s.DailyCapMinutes > 0 && minutesToday >= s.DailyCapMinutes;

        /// <summary>The mentee is held near the mentor's downlevel, so the gap reflects what the mentor gives up.</summary>
        public static bool MenteeLevelFits(int menteeLevel, int mentorRealLevel, int mentorDownLevelTo, MentorshipSettings s) =>
            menteeLevel < mentorRealLevel && Math.Abs(menteeLevel - mentorDownLevelTo) <= s.MenteeLevelTolerance;

        /// <summary>Fought, healed, cast or made quest progress recently enough.</summary>
        public static bool IsEngaged(long now, long lastQualifyingAction, MentorshipSettings s) =>
            lastQualifyingAction > 0 && now - lastQualifyingAction < s.ActivityGraceMinutes * 60_000L;

        /// <summary>No input of any kind (movement, actions, commands) for the idle grace.</summary>
        public static bool IsAway(long now, long lastInput, MentorshipSettings s) =>
            lastInput <= 0 || now - lastInput >= s.IdleGraceMinutes * 60_000L;

        /// <summary>
        /// Travelling together counts while both have fresh new-area credit and neither has gone past the
        /// travel cap since their last fight or quest step.
        /// </summary>
        public static bool TravelCounts(long now, long mentorTravelUntil, long menteeTravelUntil,
            long mentorLastAction, long menteeLastAction, MentorshipSettings s)
        {
            if (mentorTravelUntil <= now || menteeTravelUntil <= now)
                return false;

            long cap = s.TravelCapMinutes * 60_000L;
            return mentorLastAction > 0 && menteeLastAction > 0
                && now - mentorLastAction <= cap
                && now - menteeLastAction <= cap;
        }

        /// <summary>Copper earned by one eligible minute at a gold-per-hour rate.</summary>
        public static double CopperPerMinute(double goldPerHour) => goldPerHour * CopperPerGold / 60.0;
    }
}
