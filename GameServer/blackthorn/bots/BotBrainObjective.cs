using System;
using System.Collections.Generic;
using System.Numerics;
using DOL.GS.Keeps;
using DOL.GS.Scripts;
using OpenDAoC.Pathing;

namespace DOL.GS.Bots
{
    public sealed partial class BotBrain
    {
        private AutoBotObjective _realmObjective;
        private List<TravelLeg> _objectiveLegs;
        private int _objectiveLegIndex;
        private bool _objectiveLegBoarded;
        private long _objectiveLegStartedAt;
        private long _nextObjectiveUnlockCheck;
        private bool _objectiveRouted;
        private ushort _objectiveRouteRegion;
        private long _nextBoundaryRecoveryCheck;
        private bool _reachedRealmRally;
        internal bool HasVisitedRealmRally { get; private set; }
        private BotObjectiveAvoidance _objectiveAvoidance;
        private readonly BotZoneCrossingPlans _objectiveCrossings = new();
        private long _nextStalledObjectiveRouteCheck;

        internal bool HasRealmObjective => _realmObjective != null;

        internal void SetRealmObjective(AutoBotObjective objective)
        {
            if (_realmObjective == objective)
                return;
            bool clearing = _realmObjective != null && objective == null;
            _realmObjective = objective;
            SetSiegeJob(SiegeJobKind.None, null);
            _repairing = null;
            _bot.SiegeWeapon?.ReleaseControl();
            _objectiveAvoidance = objective == null ? null : new BotObjectiveAvoidance(_bot);
            _objectiveCrossings.Clear();
            _nextStalledObjectiveRouteCheck = 0;
            _reachedRealmRally = false;
            HasVisitedRealmRally = false;
            _objectiveRouted = false;
            PathBlocker = null;
            _target = null;
            _bot.TargetObject = null;
            _bot.attackComponent.StopAttack();
            _bot.StopCurrentSpellcast();
            _bot.ControlledBrain?.Disengage();
            _bot.ControlledBrain?.FollowOwner();
            StopMoving();
            ClearPath();
            _pathGateLord = null;
            _pathGate = null;
            _suspendedWallPassage = null;
            if (clearing)
                Party?.SetActivity(BotActivity.Idle, "realm objective cleared");
        }

        private GameKeepDoor _pathGate;
        private GameLiving _pathGateLord;
        private long _nextPathGateCheck;

        /// <summary>The first closed gate on this bot's navmesh path to the keep lord, or null once the way
        /// is open. Closed keep doors are BlockingDoor polygons, so the path through them shows which ones.</summary>
        internal GameLiving GateOnPathTo(GameLiving lord, AutoBotObjective objective)
        {
            long now = GameLoop.GameLoopTime;
            if (_pathGateLord == lord && now < _nextPathGateCheck
                && (_pathGate == null || (_pathGate.IsAlive && _pathGate.State != eDoorState.Open)))
                return _pathGate;
            _pathGateLord = lord;
            _nextPathGateCheck = now + 2000;
            _pathGate = FindGateOnPath(lord, objective);
            return _pathGate;
        }

        private GameKeepDoor FindGateOnPath(GameLiving lord, AutoBotObjective objective)
        {
            Zone zone = _bot.CurrentZone;
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            if (zone == null || !pathing.IsAvailable || !pathing.HasNavmesh(zone))
                return objective.ClosedGateTowards(_bot, lord);
            Vector3 start = _bot.movementComponent.PacketPosition, end = new(lord.X, lord.Y, lord.Z);
            // Gate checks run for many bots and only need the buffer while this synchronous query is
            // running. Reuse the same per-worker path buffer as ordinary navigation instead of
            // allocating a 512-node array for every check.
            WrappedPathfindingNode[] nodes = _nodeBuffer ??= new WrappedPathfindingNode[512];
            // Open way to the lord: no gate needs breaking.
            PathfindingResult open = pathing.GetPathStraight(zone, start, end, pathing.BlockingDoorAvoidanceFilters, nodes);
            if (open.Status == PathfindingStatus.PathFound && open.NodeCount > 0
                && Vector3.DistanceSquared(nodes[open.NodeCount - 1].Position, end) <= 300 * 300)
                return null;
            PathfindingResult through = pathing.GetPathStraight(zone, start, end, pathing.DefaultFilters, nodes);
            if (through.Status is PathfindingStatus.PathFound or PathfindingStatus.PartialPathFound or PathfindingStatus.BufferTooSmall)
            {
                int count = Math.Min(through.NodeCount, nodes.Length);
                Vector3 previous = start;
                for (int i = 0; i < count; i++)
                {
                    Vector3 node = nodes[i].Position;
                    if ((nodes[i].Flags & EDtPolyFlags.BlockingDoor) != 0)
                        return objective.ClosedGateNear(_bot, node, 400) ?? objective.ClosedGateNear(_bot, previous, 400)
                            ?? objective.ClosedGateTowards(_bot, lord);
                    // Straight paths only report corners: also catch a gate the segment runs through.
                    if (objective.ClosedGateNear(_bot, (previous + node) * 0.5f, 120) is GameKeepDoor middle)
                        return middle;
                    previous = node;
                }
                if (through.Status == PathfindingStatus.PathFound)
                    return null;
            }
            return objective.ClosedGateTowards(_bot, lord);
        }

        internal bool ReadyForRealmRaid(AutoBotObjective objective)
        {
            if (_realmObjective != objective)
                return false;
            // Warfront raiders go straight in, including those who fought their way past the rally or just released.
            if (objective.Warfront || objective.Forced)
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
            if (objective.Siege && ThinkSiegeJob(objective, elapsed, now))
                return;
            // Siege raiders with no job and no guard to fight wait outside the ram's gate, not back at the rally.
            if (objective.Siege && objective.Phase == BotObjectivePhase.Attacking && ReadyForRealmRaid(objective)
                && objective.SiegeState.WaitPoint is { } wait && _bot.CurrentRegionID == rally.Region)
            {
                StandUp();
                if (Vector3.DistanceSquared(new Vector3(_bot.X, _bot.Y, _bot.Z), wait.Value) > 350 * 350)
                {
                    LastTactic = "siege: going to wait by the gate for the ram";
                    WalkTo(wait.Value, 200, elapsed);
                    return;
                }
                LastTactic = "siege: waiting by the gate for the ram";
                if (TrySpreadOut(null, 0, elapsed))
                    return;
                StopMoving();
                if (!TrySummonPet())
                    TryBuffGroup(now);
                return;
            }

            // Every eligible member navigates independently, including members separated from their party.
            if (objective.AtRally(_bot))
            {
                _reachedRealmRally = true;
                HasVisitedRealmRally = true;
                if (TrySpreadOut(null, 0, elapsed))
                {
                    StandUp();
                    return;
                }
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
            if (now >= _nextObjectiveUnlockCheck && ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER)
            {
                _nextObjectiveUnlockCheck = now + 5000;
                UnlockTeleporter.UnlockNearestStartupLocation(_bot, WorldMgr.INTERACT_DISTANCE * 2);
            }
            // Same planner as /travel: teleporters, horse routes and the recall stone this bot can take.
            if (!_objectiveRouted || (_objectiveRouteRegion != here.Region && !_objectiveLegBoarded))
            {
                _objectiveRouted = true;
                _objectiveRouteRegion = here.Region;
                GamePlayer[] alone = { _bot };
                _objectiveLegs = BotTravelNetwork.Plan(here, rally, BotTravelOptions.For(alone, _bot.Realm), BotTravelOptions.Recall(alone, here));
                _objectiveLegIndex = 0;
                _objectiveLegBoarded = false;
            }
            if (_objectiveLegs == null && here.Region != rally.Region)
            {
                // Nothing this bot can take leads there: recall, as ordinary autonomous travel does.
                _bot.MoveTo(rally.Region, (int) rally.Position.X, (int) rally.Position.Y, (int) rally.Position.Z, _bot.Heading);
                return;
            }
            Vector3 goal = rally.Position;
            if (_objectiveLegs != null && _objectiveLegIndex < _objectiveLegs.Count && _objectiveLegs[_objectiveLegIndex].Kind != TravelLegKind.Walk)
            {
                TravelLeg leg = _objectiveLegs[_objectiveLegIndex];
                if (_bot.IsRiding)
                {
                    LastTactic = $"realm objective: riding to {leg.Landing.Name}";
                    return;
                }
                if (_objectiveLegBoarded)
                {
                    if (BotParty.Landed(_bot, leg))
                    {
                        _objectiveLegIndex++;
                        _objectiveLegBoarded = false;
                        _objectiveRouteRegion = _bot.CurrentRegionID;
                    }
                    else if (now - _objectiveLegStartedAt > BotParty.LegTimeoutFor(leg))
                        _objectiveRouted = false;
                    else
                        Halt();
                    return;
                }
                if (leg.Kind != TravelLegKind.Recall && (here.Region != leg.Board.Region || here.DistanceTo(leg.Board) > 200))
                {
                    if (here.Region != leg.Board.Region)
                    {
                        _objectiveRouted = false;
                        return;
                    }
                    goal = leg.Board.Position;
                    LastTactic = $"realm objective: walking to {leg.Board.Name}";
                }
                else
                {
                    Halt();
                    if (leg.Kind == TravelLegKind.Recall && (_bot.IsMoving || _bot.InCombat || _bot.IsCasting))
                        return;
                    if (BotParty.BoardAlone(_bot, leg, out string why))
                    {
                        _objectiveLegBoarded = true;
                        _objectiveLegStartedAt = now;
                        LastTactic = $"realm objective: taking {leg.Kind} {leg.Option}";
                    }
                    else
                    {
                        // Can't board here: go the old way rather than stand at the porter forever.
                        LastTactic = $"realm objective: {leg.Kind} failed ({why}); recalling";
                        _bot.MoveTo(rally.Region, (int) rally.Position.X, (int) rally.Position.Y, (int) rally.Position.Z, _bot.Heading);
                        _objectiveRouted = false;
                    }
                    return;
                }
            }
            else if (here.Region != rally.Region)
            {
                // Landed somewhere unexpected: plan again from here.
                _objectiveRouted = false;
                return;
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
                // A party can be split by a keep wall while its members report the same
                // mesh component. Plan the approach from this bot's own position.
                if (now >= _nextStalledObjectiveRouteCheck && _progressObserved
                    && now - _lastMovementProgressAt > 10000 && _hasMoveRequest
                    && now - _lastMoveAttemptAt < 2000 && _pathNote == null
                    && _pathResult.Status == PathfindingStatus.PartialPathFound && _path.Count == 0)
                {
                    _objectiveCrossings.Clear();
                    _nextStalledObjectiveRouteCheck = now + 10000;
                }
                if (!_objectiveCrossings.TryGet(zone, here.Position, goal, pathing, now, BotWrites.InBackground, out BotZoneNavigation.Portal crossing))
                {
                    Halt();
                    LastTactic = _objectiveCrossings.IsPending(zone)
                        ? "realm objective: finding a route through the zone openings"
                        : "realm objective: waiting for a verified route; retrying";
                    return;
                }
                Vector3 exit = crossing.Exit, entry = crossing.Entry;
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
            else if (_objectiveAvoidance?.Blocker is GameNPC blocker && TryRallyOnPathBlocker(blocker))
                LastTactic = $"realm objective: clearing {blocker.Name} off the path";
            else
                WalkTo(goal, stopDistance, elapsed);
        }

        /// <summary>Nearby autobots that must be on hand before a raid stops to kill a monster blocking the way.</summary>
        internal const int PathBlockerHelpers = 7;
        private const int PathBlockerHelperRange = 2500;
        private const int PathBlockerReach = 4000;
        private const int PathBlockerTriggerRange = 1500;
        private readonly List<GamePlayer> _blockerHelpers = new();

        /// <summary>Kill this monster (blocking a realm objective path) before walking on.</summary>
        internal GameNPC PathBlocker { get; private set; }

        /// <summary>
        /// A monster sits on the road with no way around it: when at least <see cref="PathBlockerHelpers"/> other
        /// autobots heading for a realm objective are close by, they all turn on it and resume afterwards.
        /// </summary>
        private bool TryRallyOnPathBlocker(GameNPC blocker)
        {
            // Walk on until the monster is close; only then is it really in the way.
            if (!CanClearPathBlocker(blocker) || !_bot.IsWithinRadius(blocker, PathBlockerTriggerRange))
                return false;
            if (PathBlocker == blocker)
                return true;
            _blockerHelpers.Clear();
            _bot.CurrentRegion.GetInRadius(_bot, eGameObjectType.PLAYER, PathBlockerHelperRange, _blockerHelpers);
            int helpers = 0;
            foreach (GamePlayer player in _blockerHelpers)
                if (IsPathBlockerHelper(player))
                    helpers++;
            if (helpers < PathBlockerHelpers)
            {
                _blockerHelpers.Clear();
                return false;
            }
            PathBlocker = blocker;
            foreach (GamePlayer player in _blockerHelpers)
                if (IsPathBlockerHelper(player))
                    ((BotPlayer) player).Brain.PathBlocker = blocker;
            _blockerHelpers.Clear();
            return true;
        }

        private bool IsPathBlockerHelper(GamePlayer player)
        {
            return player != _bot && player is BotPlayer { IsAutonomous: true } other && other.IsAlive
                && other.Realm == _bot.Realm && other.Brain?._realmObjective != null;
        }

        private bool CanClearPathBlocker(GameNPC blocker)
        {
            return blocker.IsAlive && blocker.ObjectState == GameObject.eObjectState.Active
                && blocker.CurrentRegion == _bot.CurrentRegion && _bot.IsWithinRadius(blocker, PathBlockerReach)
                && GameServer.ServerRules.IsAllowedToAttack(_bot, blocker, true);
        }

        /// <summary>The path blocker while it still needs killing; forgets it once dead, gone or far behind.</summary>
        private GameNPC CurrentPathBlocker()
        {
            if (PathBlocker != null && !CanClearPathBlocker(PathBlocker))
                PathBlocker = null;
            return PathBlocker;
        }
    }
}
