using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.GS.Scripts;

namespace DOL.GS.Bots
{
    public sealed partial class BotParty
    {
        /// <summary>A locked teleporter this close is worth going to first: every later journey gets shorter.</summary>
        internal const int UnlockDetourRange = 40_000;
        private const int UnlockArriveRadius = 150;
        private const long UnlockSearchMilliseconds = 5000;
        private const long UnlockDetourTimeoutMilliseconds = 5 * 60_000;

        private UnlockTeleporter _unlockPorter;
        private long _unlockPorterSince;
        private long _nextUnlockSearch;
        private readonly HashSet<UnlockTeleporter> _unlockAttempted = new();

        /// <summary>A journey, by way of any locked teleporter close enough to be worth the walk.</summary>
        private bool Travel(BotBrain brain, BotPlayer leader, WorldPoint goal, int arriveRadius, long elapsed, ref bool arrived)
        {
            long now = GameLoop.GameLoopTime;
            if (!UpdateUnlockPorter(leader, now))
                return TravelDirect(brain, leader, goal, arriveRadius, elapsed, ref arrived);

            UnlockTeleporter porter = _unlockPorter;
            BotActivity activity = Planner.Activity;
            bool reached = false;
            bool acting = TravelDirect(brain, leader, new WorldPoint(porter.CurrentRegionID, new Vector3(porter.X, porter.Y, porter.Z)),
                UnlockArriveRadius, elapsed, ref reached);

            // Out of reach: the walk gave up on the journey. Don't send the party straight back at it.
            if (Planner.Activity != activity)
            {
                AbandonUnlockPorter();
                return true;
            }
            if (!reached)
                return acting;

            brain.Halt();
            if (!Gathered(leader, now))
                return true;
            brain.FaceObject(porter);
            foreach (BotPlayer member in _members)
                if (member.IsAlive && member.ObjectState == GameObject.eObjectState.Active)
                    UnlockTeleporter.UnlockNearestStartupLocation(member, GatherRadius);
            leader.Brain.Say($"Unlocked the teleporter at {porter.GuildName}.");
            AbandonUnlockPorter();
            return true;
        }

        private void AbandonUnlockPorter()
        {
            if (_unlockPorter != null)
                _unlockAttempted.Add(_unlockPorter);
            _unlockPorter = null;
            _routed = false;
        }

        private bool UpdateUnlockPorter(BotPlayer leader, long now)
        {
            if (!ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER
                || Planner.Activity is not (BotActivity.TravellingToSpot or BotActivity.TravellingToTown or BotActivity.Wandering))
            {
                _unlockPorter = null;
                return false;
            }

            if (_unlockPorter != null)
            {
                if (_unlockPorter.ObjectState == GameObject.eObjectState.Active && _unlockPorter.CurrentRegionID == leader.CurrentRegionID
                    && now - _unlockPorterSince <= UnlockDetourTimeoutMilliseconds)
                    return true;
                AbandonUnlockPorter();
            }

            // Never abandon a horse or teleport already under way.
            if (now < _nextUnlockSearch || (_legs != null && _legBoarded))
                return false;
            _nextUnlockSearch = now + UnlockSearchMilliseconds;

            _unlockPorter = FindLockedPorter(leader);
            if (_unlockPorter == null)
                return false;
            _unlockPorterSince = now;
            _routed = false;
            leader.Brain.Say($"Let's unlock the teleporter at {_unlockPorter.GuildName} on the way.");
            return true;
        }

        private UnlockTeleporter FindLockedPorter(BotPlayer leader)
        {
            IReadOnlyList<string> unlockable = UnlockTeleporter.GetUnlockableLocations(leader.Realm);
            UnlockTeleporter best = null;
            int bestDistance = UnlockDetourRange;
            foreach (UnlockTeleporter porter in UnlockTeleporter.GetRealmTeleporters(leader.Realm))
            {
                if (porter.ObjectState != GameObject.eObjectState.Active || porter.CurrentRegionID != leader.CurrentRegionID
                    || _unlockAttempted.Contains(porter) || !unlockable.Contains(porter.GuildName)
                    // The level gates keep parties out of places too dangerous for them.
                    || !UnlockTeleporter.IsLocationUnlockedByLevel(leader, porter.GuildName))
                    continue;
                int distance = leader.GetDistanceTo(porter);
                if (distance < bestDistance && _members.Any(member => member.IsAlive
                    && !UnlockTeleporter.IsLocationUnlockedForPlayer(member, porter.GuildName)))
                {
                    best = porter;
                    bestDistance = distance;
                }
            }
            return best;
        }
    }
}
