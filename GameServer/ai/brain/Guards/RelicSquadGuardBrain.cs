using System;
using System.Numerics;
using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;
using DOL.GS.Movement;

namespace DOL.AI.Brain
{
    public class RelicSquadGuardBrain : KeepGuardBrain
    {
        private const string LEADERLESS_ANCHOR_PROPERTY = "RelicSquadGuardBrain.LeaderlessAnchor";

        public GuardFighterRK Leader { get; set; }
        public int FormationOffsetX { get; set; }
        public int FormationOffsetY { get; set; }

        private bool _leaderlessAnchorUsed;

        public RelicSquadGuardBrain(GuardFighterRK leader, int offsetX, int offsetY) : base()
        {
            Leader = leader;
            FormationOffsetX = offsetX;
            FormationOffsetY = offsetY;

            // Replace the standard IDLE, PATROLLING, and RETURN_TO_SPAWN states with
            // formation-aware versions. FSM.Add() overwrites by StateType key.
            FSM.Add(new RelicSquadGuardState_IDLE(this));
            FSM.Add(new RelicSquadGuardState_PATROLLING(this));
            FSM.Add(new RelicSquadGuardState_RETURN_TO_SPAWN(this));
        }

        public bool LeaderIsActive => Leader != null && Leader.IsAlive && Leader.ObjectState == GameObject.eObjectState.Active;

        public static void CaptureLeaderPatrol(GuardFighterRK leader)
        {
            if (leader == null || !leader.IsRoamingRelicGuard || leader.Component == null || string.IsNullOrEmpty(leader.PathID))
                return;

            var destination = leader.Destination;
            LeaderlessFormationAnchor anchor = new(
                leader.PathID,
                leader.CurrentPathPoint,
                leader.X,
                leader.Y,
                leader.Z,
                leader.IsDestinationValid,
                (int)Math.Round(destination.X),
                (int)Math.Round(destination.Y),
                (int)Math.Round(destination.Z),
                leader.Heading,
                leader.MaxSpeed,
                leader.MaxSpeedBase);

            if (anchor.IsValid)
                leader.Component.TempProperties.SetProperty(LEADERLESS_ANCHOR_PROPERTY, anchor);
        }

        public static void ClearLeaderlessPatrol(GuardFighterRK leader)
        {
            leader?.Component?.TempProperties.RemoveProperty(LEADERLESS_ANCHOR_PROPERTY);
        }

        public void ResumeLeaderFormation()
        {
            if (!_leaderlessAnchorUsed)
                return;

            Leader?.Component?.TempProperties.RemoveProperty(LEADERLESS_ANCHOR_PROPERTY);
            _leaderlessAnchorUsed = false;
        }

        public bool TryGetLeaderlessFormationTarget(out int x, out int y, out int z, out ushort heading,
            out short currentSpeed, out short maxSpeed, out short maxSpeedBase, out bool isMoving)
        {
            x = y = z = 0;
            heading = 0;
            currentSpeed = maxSpeed = maxSpeedBase = 0;
            isMoving = false;

            if (Leader == null)
                return false;

            GameKeepComponent component = Leader.Component;
            if (component == null)
                return false;

            LeaderlessFormationAnchor anchor = component.TempProperties.GetProperty<LeaderlessFormationAnchor>(LEADERLESS_ANCHOR_PROPERTY);
            if (anchor == null)
            {
                var destination = Leader.Destination;
                anchor = new LeaderlessFormationAnchor(
                    Leader.PathID,
                    Leader.CurrentPathPoint,
                    Leader.X,
                    Leader.Y,
                    Leader.Z,
                    Leader.IsDestinationValid,
                    (int)Math.Round(destination.X),
                    (int)Math.Round(destination.Y),
                    (int)Math.Round(destination.Z),
                    Leader.Heading,
                    Leader.MaxSpeed,
                    Leader.MaxSpeedBase);

                if (!anchor.IsValid)
                    return false;

                // TempProperties is synchronized. TrySetProperty also makes anchor
                // publication safe if two guard brains see the death simultaneously.
                if (!component.TempProperties.TrySetProperty(LEADERLESS_ANCHOR_PROPERTY, anchor))
                    anchor = component.TempProperties.GetProperty<LeaderlessFormationAnchor>(LEADERLESS_ANCHOR_PROPERTY);
            }

            if (anchor == null || !anchor.TryGetState(GameLoop.GameLoopTime, out x, out y, out z,
                    out heading, out currentSpeed, out maxSpeed, out maxSpeedBase, out isMoving))
                return false;

            _leaderlessAnchorUsed = true;
            return true;
        }
    }

    /// <summary>
    /// A single shared patrol cursor used while the real leader is dead. It follows the
    /// leader's path continuously, so all surviving guards receive the same anchor position
    /// and retain their existing formation offsets and movement rules.
    /// </summary>
    internal sealed class LeaderlessFormationAnchor
    {
        private readonly object _syncRoot = new();
        private readonly PathPoint _firstPathPoint;
        private readonly short _maxSpeed;
        private readonly short _maxSpeedBase;

        private PathPoint _currentPathPoint;
        private bool _reversing;
        private bool _isMoving;
        private long _waitRemaining;
        private long _lastUpdateTick;
        private double _x;
        private double _y;
        private double _z;
        private ushort _heading;

        public bool IsValid => _firstPathPoint != null && _currentPathPoint != null;

        public LeaderlessFormationAnchor(string pathId, PathPoint lastPathPoint, int x, int y, int z,
            bool destinationValid, int destinationX, int destinationY, int destinationZ, ushort heading,
            short maxSpeed, short maxSpeedBase)
        {
            _firstPathPoint = MovementMgr.LoadPath(pathId);
            if (_firstPathPoint == null)
                return;

            _x = x;
            _y = y;
            _z = z;
            _heading = heading;
            _maxSpeed = maxSpeed;
            _maxSpeedBase = maxSpeedBase;
            _lastUpdateTick = GameLoop.GameLoopTime;

            _currentPathPoint = FindPoint(lastPathPoint) ??
                (destinationValid ? FindPoint(destinationX, destinationY, destinationZ) : null) ??
                FindClosestPoint();

            if (_currentPathPoint == null)
                return;

            if (IsAtCurrentPoint())
                AdvanceAfterArrival();
            else
                _isMoving = true;
        }

        public bool TryGetState(long now, out int x, out int y, out int z, out ushort heading,
            out short currentSpeed, out short maxSpeed, out short maxSpeedBase, out bool isMoving)
        {
            lock (_syncRoot)
            {
                Update(now);
                x = (int)Math.Round(_x);
                y = (int)Math.Round(_y);
                z = (int)Math.Round(_z);
                heading = _heading;
                currentSpeed = _isMoving ? GetSpeed(_currentPathPoint) : (short)0;
                maxSpeed = _maxSpeed;
                maxSpeedBase = _maxSpeedBase;
                isMoving = _isMoving;
                return IsValid;
            }
        }

        private void Update(long now)
        {
            if (!IsValid || now <= _lastUpdateTick)
                return;

            double remaining = now - _lastUpdateTick;
            _lastUpdateTick = now;

            // A malformed path must not be able to spin the game loop forever.
            int transitions = 0;
            while (remaining > 0 && IsValid && transitions++ < 1000)
            {
                if (_waitRemaining > 0)
                {
                    if (remaining < _waitRemaining)
                    {
                        _waitRemaining -= (long)remaining;
                        _isMoving = false;
                        return;
                    }

                    remaining -= _waitRemaining;
                    _waitRemaining = 0;
                    AdvancePathPoint();
                    continue;
                }

                double dx = _currentPathPoint.X - _x;
                double dy = _currentPathPoint.Y - _y;
                double dz = _currentPathPoint.Z - _z;
                double distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);

                if (distance <= 0.01)
                {
                    _x = _currentPathPoint.X;
                    _y = _currentPathPoint.Y;
                    _z = _currentPathPoint.Z;
                    AdvanceAfterArrival();
                    continue;
                }

                short speed = GetSpeed(_currentPathPoint);
                if (speed <= 0)
                {
                    _isMoving = false;
                    return;
                }

                double travel = speed * remaining / 1000.0;
                if (travel < distance)
                {
                    double ratio = travel / distance;
                    _x += dx * ratio;
                    _y += dy * ratio;
                    _z += dz * ratio;
                    _heading = CalculateHeading(_x, _y, _currentPathPoint.X, _currentPathPoint.Y);
                    _isMoving = true;
                    return;
                }

                _x = _currentPathPoint.X;
                _y = _currentPathPoint.Y;
                _z = _currentPathPoint.Z;
                _heading = CalculateHeading(_x, _y, _currentPathPoint.X, _currentPathPoint.Y);
                remaining -= distance * 1000.0 / speed;
                AdvanceAfterArrival();
            }

            _isMoving = IsValid && _waitRemaining == 0 && !IsAtCurrentPoint();
        }

        private void AdvanceAfterArrival()
        {
            if (_currentPathPoint.WaitTime > 0)
            {
                _waitRemaining = _currentPathPoint.WaitTime * 100L;
                _isMoving = false;
                return;
            }

            AdvancePathPoint();
        }

        private void AdvancePathPoint()
        {
            PathPoint next = _reversing ? _currentPathPoint.Prev : _currentPathPoint.Next;
            if (next == null)
            {
                switch (_currentPathPoint.Type)
                {
                    case EPathType.Loop:
                        next = _firstPathPoint;
                        break;
                    case EPathType.Path_Reverse:
                        _reversing = !_reversing;
                        next = _reversing ? _currentPathPoint.Prev : _currentPathPoint.Next;
                        break;
                    case EPathType.Once:
                        _currentPathPoint = null;
                        _isMoving = false;
                        return;
                }
            }

            if (next == null || next == _currentPathPoint)
            {
                _isMoving = false;
                return;
            }

            _currentPathPoint = next;
            _heading = CalculateHeading(_x, _y, _currentPathPoint.X, _currentPathPoint.Y);
            _isMoving = true;
        }

        private short GetSpeed(PathPoint point)
        {
            if (point.MaxSpeed <= 0)
                return _maxSpeed;

            if (_maxSpeed <= 0)
                return point.MaxSpeed;

            return Math.Min(point.MaxSpeed, _maxSpeed);
        }

        private bool IsAtCurrentPoint()
        {
            double dx = _currentPathPoint.X - _x;
            double dy = _currentPathPoint.Y - _y;
            double dz = _currentPathPoint.Z - _z;
            return dx * dx + dy * dy + dz * dz <= 0.01;
        }

        private PathPoint FindPoint(PathPoint pathPoint)
        {
            return pathPoint == null ? null : FindPoint(pathPoint.X, pathPoint.Y, pathPoint.Z);
        }

        private PathPoint FindPoint(int x, int y, int z)
        {
            for (PathPoint point = _firstPathPoint; point != null; point = point.Next)
            {
                if (point.X == x && point.Y == y && point.Z == z)
                    return point;
            }

            return null;
        }

        private PathPoint FindClosestPoint()
        {
            PathPoint closest = null;
            double closestDistance = double.MaxValue;

            for (PathPoint point = _firstPathPoint; point != null; point = point.Next)
            {
                double dx = point.X - _x;
                double dy = point.Y - _y;
                double dz = point.Z - _z;
                double distance = dx * dx + dy * dy + dz * dz;

                if (distance < closestDistance)
                {
                    closestDistance = distance;
                    closest = point;
                }
            }

            return closest;
        }

        private static ushort CalculateHeading(double x, double y, int targetX, int targetY)
        {
            double heading = Math.Atan2(-(targetX - x), targetY - y) * Point2D.RADIAN_TO_HEADING;
            if (heading < 0)
                heading += 4096;

            return (ushort)heading;
        }
    }

    /// <summary>
    /// Skips the IsNearSpawn check — guards track their leader, not a fixed spawn point —
    /// and transitions immediately to PATROLLING (formation movement) when the leader is active.
    /// </summary>
    internal class RelicSquadGuardState_IDLE : StandardMobState_IDLE
    {
        public RelicSquadGuardState_IDLE(RelicSquadGuardBrain brain) : base(brain) { }

        public override void Think()
        {
            if (_brain.CheckSpells(StandardMobBrain.eCheckSpellType.Defensive))
                return;

            RelicSquadGuardBrain brain = (RelicSquadGuardBrain)_brain;

            if (brain.LeaderIsActive)
            {
                _brain.FSM.SetCurrentState(eFSMStateType.PATROLLING);
                return;
            }

            // Leader is gone: keep the squad in its patrol state and only check
            // proximity aggro. The patrol state follows the shared formation anchor.
            if (_brain.CheckProximityAggro())
            {
                _brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                return;
            }

            _brain.FSM.SetCurrentState(eFSMStateType.PATROLLING);
        }
    }

    /// <summary>
    /// Inherits from StandardMobState_PATROLLING and overrides Think() to drive formation
    /// movement around the leader instead of checking IsMovingOnPath. WalkTo hands off to
    /// MovementComponent which ticks every game loop frame independently of the NPC think
    /// interval, so guards move smoothly between think ticks.
    /// </summary>
    internal class RelicSquadGuardState_PATROLLING : StandardMobState_PATROLLING
    {
        private const int FOLLOW_DISTANCE_CHECK = 5;
        private const int CATCH_UP_DISTANCE = 30;
        private const int COMBAT_BREAK_DISTANCE = 3500;
        private const int MOVEMENT_LOOKAHEAD_MARGIN_MS = 100;
        private const float CATCH_UP_SPEED_MULTIPLIER = 1.3f;

        public RelicSquadGuardState_PATROLLING(RelicSquadGuardBrain brain) : base(brain) { }

        public override void Enter()
        {
            // Do not call base — it would start path-point movement and clear the aggro list.
        }

        public override void Exit()
        {
            // Formation movement uses WalkTo, not an independent guard path.
        }

        public override void Think()
        {
            if (_brain.CheckSpells(StandardMobBrain.eCheckSpellType.Defensive))
                return;

            if (_brain.CheckProximityAggro())
            {
                _brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                return;
            }

            RelicSquadGuardBrain brain = (RelicSquadGuardBrain)_brain;

            if (!brain.LeaderIsActive)
            {
                if (brain.TryGetLeaderlessFormationTarget(out int targetX, out int targetY, out int targetZ,
                        out ushort heading, out short currentSpeed, out short maxSpeed,
                        out short maxSpeedBase, out bool isMoving))
                {
                    FollowFormation(brain, targetX, targetY, targetZ, heading, currentSpeed,
                        maxSpeed, maxSpeedBase, isMoving);
                }

                return;
            }

            brain.ResumeLeaderFormation();

            FollowFormation(brain,
                brain.Leader.X,
                brain.Leader.Y,
                brain.Leader.Z,
                brain.Leader.Heading,
                brain.Leader.CurrentSpeed,
                brain.Leader.MaxSpeed,
                brain.Leader.MaxSpeedBase,
                brain.Leader.IsMoving);
        }

        private void FollowFormation(RelicSquadGuardBrain brain, int targetX, int targetY, int targetZ,
            ushort heading, short leaderCurrentSpeed, short leaderMaxSpeed, short leaderMaxSpeedBase,
            bool leaderIsMoving)
        {
            if (_brain.Body.MaxSpeedBase != leaderMaxSpeedBase)
                _brain.Body.MaxSpeedBase = leaderMaxSpeedBase;

            targetX += brain.FormationOffsetX;
            targetY += brain.FormationOffsetY;

            int dx = _brain.Body.X - targetX;
            int dy = _brain.Body.Y - targetY;
            int distanceSquared = dx * dx + dy * dy;

            if (distanceSquared > COMBAT_BREAK_DISTANCE * COMBAT_BREAK_DISTANCE)
            {
                _brain.Body.MoveTo(_brain.Body.CurrentRegionID, targetX, targetY, targetZ, heading);
                return;
            }

            if (leaderIsMoving)
            {
                // Think() only refreshes the leader position every 500 ms. Aim just beyond the
                // next refresh so WalkTo does not reach a stale position and send a stop packet.
                float lookaheadSeconds = (_brain.ThinkInterval + MOVEMENT_LOOKAHEAD_MARGIN_MS) / 1000f;
                float lookaheadDistance = leaderCurrentSpeed * lookaheadSeconds;
                double headingRadians = heading * Point2D.HEADING_TO_RADIAN;
                Vector3 movementTarget = new(
                    targetX - (float)Math.Sin(headingRadians) * lookaheadDistance,
                    targetY + (float)Math.Cos(headingRadians) * lookaheadDistance,
                    targetZ);

                short moveSpeed = distanceSquared > CATCH_UP_DISTANCE * CATCH_UP_DISTANCE
                    ? (short)(leaderCurrentSpeed * CATCH_UP_SPEED_MULTIPLIER)
                    : leaderCurrentSpeed;

                _brain.Body.WalkTo(movementTarget, moveSpeed);
            }
            else
            {
                if (distanceSquared > FOLLOW_DISTANCE_CHECK * FOLLOW_DISTANCE_CHECK)
                    _brain.Body.WalkTo(new Vector3(targetX, targetY, targetZ), leaderMaxSpeed);
                else if (_brain.Body.IsMoving)
                    _brain.Body.StopMoving();
            }
        }
    }

    /// <summary>
    /// Updates SpawnPoint to the leader's current formation slot each tick so that
    /// IsNearSpawn fires correctly and ReturnToSpawnPoint walks toward the leader
    /// rather than the original world spawn.
    /// </summary>
    internal class RelicSquadGuardState_RETURN_TO_SPAWN : GuardState_RETURN_TO_SPAWN
    {
        public RelicSquadGuardState_RETURN_TO_SPAWN(RelicSquadGuardBrain brain) : base(brain) { }

        public override void Think()
        {
            RelicSquadGuardBrain brain = (RelicSquadGuardBrain)_brain;

            if (brain.Leader != null && brain.Leader.IsAlive && brain.Leader.ObjectState == GameObject.eObjectState.Active)
            {
                _brain.Body.SpawnPoint.X = brain.Leader.X + brain.FormationOffsetX;
                _brain.Body.SpawnPoint.Y = brain.Leader.Y + brain.FormationOffsetY;
                _brain.Body.SpawnPoint.Z = brain.Leader.Z;
            }

            base.Think();
        }
    }
}
