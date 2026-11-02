using System.Numerics;

namespace DOL.GS.Bots
{
    public sealed partial class BotBrain
    {
        private AutoBotObjective _realmObjective;
        private TravelPlan _objectiveRoute;
        private bool _objectiveRouted;
        private ushort _objectiveRouteRegion;
        private long _nextBoundaryRecoveryCheck;
        private bool _reachedRealmRally;
        internal bool HasVisitedRealmRally { get; private set; }
        private BotObjectiveAvoidance _objectiveAvoidance;

        internal void SetRealmObjective(AutoBotObjective objective)
        {
            if (_realmObjective == objective)
                return;
            bool clearing = _realmObjective != null && objective == null;
            _realmObjective = objective;
            _objectiveAvoidance = objective == null ? null : new BotObjectiveAvoidance(_bot);
            _reachedRealmRally = false;
            HasVisitedRealmRally = false;
            _objectiveRouted = false;
            _target = null;
            _bot.TargetObject = null;
            _bot.attackComponent.StopAttack();
            _bot.StopCurrentSpellcast();
            _bot.ControlledBrain?.Disengage();
            _bot.ControlledBrain?.FollowOwner();
            StopMoving();
            ClearPath();
            _suspendedWallPassage = null;
            if (clearing)
                Party?.SetActivity(BotActivity.Idle, "realm objective cleared");
        }

        internal bool ReadyForRealmRaid(AutoBotObjective objective)
        {
            if (_realmObjective != objective)
                return false;
            // Warfront raiders go straight in, including those who fought their way past the rally or just released.
            if (objective.Warfront)
                return true;
            if (!_reachedRealmRally && objective.AtRally(_bot))
            {
                _reachedRealmRally = true;
                HasVisitedRealmRally = true;
            }
            return _reachedRealmRally;
        }

        private void ThinkRealmObjective(long elapsed, long now)
        {
            AutoBotObjective objective = _realmObjective;
            WorldPoint rally = objective.Rally;
            LastTactic = $"realm objective: {objective.Name}, {objective.Phase}";

            // Every eligible member navigates independently, including members separated from their party.
            if (objective.AtRally(_bot))
            {
                _reachedRealmRally = true;
                HasVisitedRealmRally = true;
                StopMoving();
                if (_bot.IsSprinting)
                    _bot.Sprint(false);
                if (TrySummonPet() || TryBuffGroup(now))
                    return;
                bool rest = !Fighting && (_bot.HealthPercent < 95 || (_bot.MaxMana > 0 && _bot.ManaPercent < 95));
                if (rest != _bot.IsSitting)
                    _bot.Sit(rest);
                return;
            }
            StandUp();
            if (_portalPassage is BotMovementSafety.PortalPassage recovery && recovery.From == recovery.To)
            {
                LastTactic = "realm objective: walking out of a boundary mesh margin";
                WalkStraightTo(recovery.End, 0, elapsed);
                return;
            }
            if (now >= _nextBoundaryRecoveryCheck)
            {
                _nextBoundaryRecoveryCheck = now + 5000;
                bool found = BotBoundaryRecovery.TryFindPassage(_bot.CurrentRegion, PathfindingProvider.Instance,
                    _bot.movementComponent.PacketPosition, out bool needsRecovery, out recovery);
                if (needsRecovery)
                {
                    if (found)
                    {
                        _portalPassage = recovery;
                        WalkStraightTo(recovery.End, 0, elapsed);
                        LastTactic = "realm objective: walking out of a boundary mesh margin";
                    }
                    else
                    {
                        Halt();
                        LastTactic = "realm objective: no clear exit from boundary mesh margin; retrying";
                    }
                    return;
                }
            }
            WorldPoint here = new(_bot.CurrentRegionID, _bot.movementComponent.PacketPosition);
            if (!_objectiveRouted || _objectiveRouteRegion != here.Region)
            {
                _objectiveRouted = true;
                _objectiveRouteRegion = here.Region;
                _objectiveRoute = TravelRoute.Plan(here, rally, BotParty.Teleporters(_bot), BotParty.Destinations(_bot.Realm));
            }
            if (_objectiveRoute.Kind == TravelKind.Direct && here.Region != rally.Region)
            {
                // Same recall fallback as ordinary autonomous travel when regions have no porter route.
                _bot.MoveTo(rally.Region, (int) rally.Position.X, (int) rally.Position.Y, (int) rally.Position.Z, _bot.Heading);
                return;
            }
            Vector3 goal = rally.Position;
            if (_objectiveRoute.Kind == TravelKind.Teleporter)
            {
                WorldPoint porter = _objectiveRoute.Teleporter;
                if (here.DistanceTo(porter) <= 200)
                {
                    WorldPoint destination = _objectiveRoute.PortDestination;
                    _bot.MoveTo(destination.Region, (int) destination.Position.X, (int) destination.Position.Y, (int) destination.Position.Z, _bot.Heading);
                    _objectiveRouted = false;
                    return;
                }
                goal = porter.Position;
            }
            bool sprint = here.DistanceTo(rally) > 3000 && _bot.EndurancePercent > (_bot.IsSprinting ? 15 : 50);
            if (sprint != _bot.IsSprinting)
                _bot.Sprint(sprint);
            Zone zone = _bot.CurrentZone;
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            bool separated = zone != null && zone.IsPointInZone(goal)
                && pathing.TryGetConnectivityComponent(zone, here.Position, out ulong from, out bool fromComplete)
                && pathing.TryGetConnectivityComponent(zone, goal, out ulong to, out bool toComplete)
                && fromComplete && toComplete && from != to;
            if (zone != null && (!zone.IsPointInZone(goal) || separated))
            {
                if (Party == null || !Party.TryZoneCrossing(zone, here.Position, goal, out Vector3 exit, out Vector3 entry))
                {
                    Halt();
                    LastTactic = Party?.IsZoneRoutePending(zone) == true
                        ? "realm objective: finding a route through the zone openings"
                        : "realm objective: waiting for a verified route; retrying";
                    return;
                }
                bool localPassage = zone.IsPointInZone(entry);
                if (Vector3.Distance(here.Position, exit) <= (localPassage ? 4 : 48))
                    WalkStraightTo(entry, localPassage ? 0 : 4, elapsed);
                else
                    WalkObjectiveLeg(zone, exit, localPassage ? 0 : 24, elapsed, now);
            }
            else
                WalkObjectiveLeg(zone, goal, 150, elapsed, now);
        }

        private void WalkObjectiveLeg(Zone zone, Vector3 goal, int stopDistance, long elapsed, long now)
        {
            if (_objectiveAvoidance != null && _objectiveAvoidance.TryGet(zone, goal, now, out Vector3 detour))
            {
                LastTactic = "realm objective: going around an aggressive camp";
                WalkTo(detour, 60, elapsed);
            }
            else
                WalkTo(goal, stopDistance, elapsed);
        }
    }
}
