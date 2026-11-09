using System;

namespace DOL.GS.Bots
{
    public enum BotActivity
    {
        /// <summary>Just arrived in the world or back on its feet: decide what to do.</summary>
        Idle,
        /// <summary>Looking for a hunting spot suited to the party's level.</summary>
        ChoosingSpot,
        /// <summary>On the way to the hunting spot.</summary>
        TravellingToSpot,
        /// <summary>At the spot, pulling and killing monsters.</summary>
        Hunting,
        /// <summary>Sitting until health and power are back.</summary>
        Resting,
        /// <summary>On the way home to train and shop.</summary>
        TravellingToTown,
        /// <summary>Visiting the trainer and merchant.</summary>
        InTown,
        /// <summary>Opening this week's Time Trial and going through the portal.</summary>
        StartingTrial,
        /// <summary>Inside a Time Trial, clearing its objectives.</summary>
        InTrial,
        /// <summary>Everyone is dead: release and start again from town.</summary>
        Dead,
        /// <summary>A wanderer on its way somewhere new, killing what it passes and looking for a group.</summary>
        Wandering,
        /// <summary>Following a quest together, with each member keeping its own journal.</summary>
        Questing
    }

    /// <summary>What the planner needs to know about a party, gathered each think from the world.</summary>
    public struct PartySnapshot
    {
        public int Size;
        public int Level;
        public int LevelAtLastTown;
        public int LowestHealthPercent;
        /// <summary>Lowest power among members that use power; 100 when none do.</summary>
        public int LowestManaPercent;
        public bool AnyDead;
        public bool AllDead;
        public bool InCombat;
        public bool HasSpot;
        /// <summary>The level band the current spot was chosen for, or 0.</summary>
        public int SpotLevel;
        /// <summary>The camp's monsters now con below the colours the party hunts.</summary>
        public bool SpotOutlevelled;
        /// <summary>Monsters worth pulling around the spot right now.</summary>
        public int PreyAtSpot;
        /// <summary>Fewer monsters than this at the camp and it is running dry.</summary>
        public int PreyToStay;
        /// <summary>How long the leader's search for a pull has been coming up empty, or 0.</summary>
        public long MillisecondsNothingPullable;
        public bool ArrivedAtSpot;
        public bool ArrivedInTown;
        public bool TownErrandsDone;
        /// <summary>A failed town journey is cooling down before another attempt.</summary>
        public bool TownVisitDeferred;
        public bool EconomyVisitWanted;
        public bool InTrialRegion;
        /// <summary>A Time Trial could be started now (group big enough, one available, not done recently).</summary>
        public bool TrialWanted;
        public bool HasQuest;
        /// <summary>A lone wanderer: roams between camps instead of settling at one.</summary>
        public bool Wanders;
        /// <summary>A wanderer reached the place it set out for.</summary>
        public bool ArrivedAtRoamPoint;
        /// <summary>The party's own rest settings (<see cref="BotPolicy"/>); 0 for the defaults.</summary>
        public int RestBelowManaPercent;
        public int RestUntilHealthPercent;
        public int RestUntilManaPercent;
        /// <summary>Milliseconds spent in the current activity.</summary>
        public long MillisecondsInActivity;
    }

    /// <summary>
    /// Decides what an autonomous party does next. Pure: reads a <see cref="PartySnapshot"/> and
    /// moves between <see cref="BotActivity"/> states; <see cref="BotParty"/> carries the decisions out.
    /// </summary>
    public sealed class ActivityPlanner
    {
        // Players chain pulls and sit only when someone is really low; healers top up the rest. Resting
        // was a third of the best groups' time: they get up at 75% health and 60% power.
        public const int RestBelowHealthPercent = 50;
        public const int RestBelowManaPercent = 25;
        public const int RestUntilHealthPercent = 75;
        public const int RestUntilManaPercent = 60;
        /// <summary>Go to town to train and refresh gear every this many levels.</summary>
        public const int LevelsBetweenTownVisits = 5;
        /// <summary>Give up on a camp that has had too little to pull for this long.</summary>
        public const long EmptySpotMilliseconds = 30_000;
        /// <summary>Leave a camp after this long with nothing to pull, however many monsters it still counts.</summary>
        public const long NothingPullableMilliseconds = 60_000;
        /// <summary>Give up on a journey that takes longer than this.</summary>
        public const long TravelTimeoutMilliseconds = 15 * 60_000;
        /// <summary>Wait this long after finding no spot before looking again.</summary>
        public const long NoSpotRetryMilliseconds = 30_000;
        public const long TrialTimeoutMilliseconds = 45 * 60_000;
        public const long TrialStartTimeoutMilliseconds = 60_000;
        /// <summary>A wanderer hunts a camp this long, then moves on.</summary>
        public const long WandererCampMilliseconds = 5 * 60_000;

        public BotActivity Activity { get; private set; } = BotActivity.Idle;

        /// <summary>Where to go back to after resting.</summary>
        public BotActivity ResumeAfterRest { get; private set; } = BotActivity.Hunting;

        /// <summary>Set when <see cref="Activity"/> changed in the last <see cref="Update"/>.</summary>
        public bool Changed { get; private set; }

        /// <summary>Why the last change happened, for /autobot info.</summary>
        public string Reason { get; private set; } = "just arrived";

        private long _emptySince = -1;

        public BotActivity Update(PartySnapshot s)
        {
            Changed = false;

            if (s.AllDead)
            {
                if (Activity != BotActivity.Dead)
                    Set(BotActivity.Dead, "everyone died");
                return Activity;
            }

            if (Activity == BotActivity.Dead)
            {
                // Released: start the day again from town.
                Set(BotActivity.Idle, "back on our feet");
                return Activity;
            }

            // Inside a trial the trial decides; leaving it (finished, failed or timed out) ends it.
            if (Activity == BotActivity.InTrial)
            {
                if (!s.InTrialRegion)
                    Set(BotActivity.Idle, "trial over");
                return Activity;
            }

            if (Activity == BotActivity.StartingTrial)
            {
                if (s.InTrialRegion)
                    Set(BotActivity.InTrial, "entered the trial");
                else if (s.MillisecondsInActivity > TrialStartTimeoutMilliseconds)
                    Set(BotActivity.Idle, "trial did not start");
                return Activity;
            }

            if (s.InTrialRegion)
            {
                Set(BotActivity.InTrial, "found ourselves in a trial");
                return Activity;
            }

            // Fights are handled by the brains; plans wait until they are over.
            if (s.InCombat)
                return Activity;

            if (Activity == BotActivity.Resting)
            {
                if (!s.AnyDead && s.LowestHealthPercent >= Or(s.RestUntilHealthPercent, RestUntilHealthPercent) && s.LowestManaPercent >= Or(s.RestUntilManaPercent, RestUntilManaPercent))
                    Set(ResumeAfterRest, "rested");
                return Activity;
            }

            if (NeedsRest(s) && Activity is BotActivity.Hunting or BotActivity.Idle or BotActivity.InTown or BotActivity.Wandering or BotActivity.Questing)
            {
                ResumeAfterRest = Activity is BotActivity.InTown or BotActivity.Hunting or BotActivity.Wandering or BotActivity.Questing ? Activity : BotActivity.Idle;
                Set(BotActivity.Resting, s.AnyDead ? "waiting for the fallen" : "low on health or power");
                return Activity;
            }

            switch (Activity)
            {
                case BotActivity.Idle:
                    if (!s.TownVisitDeferred && (s.Level - s.LevelAtLastTown >= LevelsBetweenTownVisits || s.EconomyVisitWanted))
                        Set(BotActivity.TravellingToTown, "time to train");
                    else if (s.HasQuest)
                        Set(BotActivity.Questing, "found a quest");
                    else if (s.TrialWanted)
                        Set(BotActivity.StartingTrial, "Time Trial");
                    else if (s.Wanders)
                        Set(BotActivity.Wandering, "off wandering");
                    else
                        Set(BotActivity.ChoosingSpot, "looking for a camp");
                    break;

                case BotActivity.Wandering:
                    if (!s.TownVisitDeferred && (s.Level - s.LevelAtLastTown >= LevelsBetweenTownVisits || s.EconomyVisitWanted))
                        Set(BotActivity.TravellingToTown, "time to train");
                    else if (s.HasQuest)
                        Set(BotActivity.Questing, "found a quest");
                    else if (s.ArrivedAtRoamPoint)
                        Set(BotActivity.ChoosingSpot, "looking for a camp around here");
                    else if (s.MillisecondsInActivity > TravelTimeoutMilliseconds)
                        Set(BotActivity.Idle, "lost the way");
                    break;

                case BotActivity.ChoosingSpot:
                    if (s.HasQuest)
                        Set(BotActivity.Questing, "found a quest");
                    else if (s.HasSpot)
                        Set(BotActivity.TravellingToSpot, "found a camp");
                    else if (s.MillisecondsInActivity > NoSpotRetryMilliseconds)
                        Set(BotActivity.Idle, "no camp found");
                    break;

                case BotActivity.TravellingToSpot:
                    if (s.ArrivedAtSpot)
                        Set(BotActivity.Hunting, "arrived");
                    else if (s.MillisecondsInActivity > TravelTimeoutMilliseconds)
                        Set(BotActivity.ChoosingSpot, "could not get there");
                    break;

                case BotActivity.Hunting:
                    if (!s.TownVisitDeferred && (s.Level - s.LevelAtLastTown >= LevelsBetweenTownVisits || s.EconomyVisitWanted))
                        Set(BotActivity.TravellingToTown, "time to train");
                    else if (s.HasQuest)
                        Set(BotActivity.Questing, "found a quest");
                    else if (s.TrialWanted)
                        Set(BotActivity.StartingTrial, "Time Trial");
                    else if (s.Wanders && s.MillisecondsInActivity > WandererCampMilliseconds)
                        Set(BotActivity.Wandering, "moving on");
                    else if (s.SpotOutlevelled)
                        Set(BotActivity.ChoosingSpot, "outlevelled the camp");
                    else if (UpdateEmpty(s) || s.MillisecondsNothingPullable >= NothingPullableMilliseconds)
                        Set(s.Wanders ? BotActivity.Wandering : BotActivity.ChoosingSpot, "camp is empty");
                    break;

                case BotActivity.Questing:
                    if (!s.HasQuest)
                        Set(BotActivity.Idle, "quest finished or deferred");
                    else if (!s.TownVisitDeferred && (s.Level - s.LevelAtLastTown >= LevelsBetweenTownVisits || s.EconomyVisitWanted))
                        Set(BotActivity.TravellingToTown, "time to train");
                    break;

                case BotActivity.TravellingToTown:
                    if (s.ArrivedInTown)
                        Set(BotActivity.InTown, "in town");
                    else if (s.MillisecondsInActivity > TravelTimeoutMilliseconds)
                        Set(BotActivity.ChoosingSpot, "could not reach town");
                    break;

                case BotActivity.InTown:
                    if (s.TownErrandsDone)
                        Set(s.HasQuest ? BotActivity.Questing : BotActivity.ChoosingSpot, "trained and shopped");
                    break;
            }

            return Activity;
        }

        public static bool NeedsRest(PartySnapshot s)
        {
            return s.AnyDead || s.LowestHealthPercent < RestBelowHealthPercent || s.LowestManaPercent < Or(s.RestBelowManaPercent, RestBelowManaPercent);
        }

        private static int Or(int value, int otherwise) => value > 0 ? value : otherwise;

        /// <summary>Forces an activity, e.g. from /autobot or when restoring after a restart.</summary>
        public void Set(BotActivity activity, string reason)
        {
            if (activity != Activity)
                Changed = true;
            Activity = activity;
            Reason = reason;
            _emptySince = -1;
        }

        private bool UpdateEmpty(PartySnapshot s)
        {
            if (s.PreyAtSpot >= Math.Max(1, s.PreyToStay))
            {
                _emptySince = -1;
                return false;
            }

            if (_emptySince < 0)
                _emptySince = s.MillisecondsInActivity;
            return s.MillisecondsInActivity - _emptySince >= EmptySpotMilliseconds;
        }
    }
}
