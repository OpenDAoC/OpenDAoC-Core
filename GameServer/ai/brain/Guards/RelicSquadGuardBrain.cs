using DOL.GS;
using DOL.GS.Keeps;

namespace DOL.AI.Brain
{
    public class RelicSquadGuardBrain : KeepGuardBrain
    {
        public GuardFighterRK Leader { get; set; }
        public int FormationOffsetX { get; set; }
        public int FormationOffsetY { get; set; }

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
    }

    /// <summary>
    /// Skips the IsNearSpawn check — guards track their leader, not a fixed spawn point —
    /// and transitions immediately to PATROLLING (formation movement) when the leader is active.
    /// </summary>
    internal class RelicSquadGuardState_IDLE : StandardMobState_IDLE
    {
        public RelicSquadGuardState_IDLE(RelicSquadGuardBrain brain) : base(brain)
        {
            StateType = eFSMStateType.IDLE;
        }

        public override void Think()
        {
            if (_brain.CheckSpells(StandardMobBrain.eCheckSpellType.Defensive))
                return;

            RelicSquadGuardBrain brain = (RelicSquadGuardBrain)_brain;

            if (brain.Leader != null && brain.Leader.IsAlive && brain.Leader.ObjectState == GameObject.eObjectState.Active)
            {
                _brain.FSM.SetCurrentState(eFSMStateType.PATROLLING);
                return;
            }

            // Leader is gone: only check for proximity aggro; no IsNearSpawn, no roaming.
            if (_brain.CheckProximityAggro())
                _brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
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
        private const float CATCH_UP_SPEED_MULTIPLIER = 1.3f;

        public RelicSquadGuardState_PATROLLING(RelicSquadGuardBrain brain) : base(brain)
        {
            StateType = eFSMStateType.PATROLLING;
        }

        public override void Enter()
        {
            // Do not call base — it would start path-point movement and clear the aggro list.
        }

        public override void Exit()
        {
            // Do not call base — it would stop path-point movement.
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

            if (brain.Leader == null || !brain.Leader.IsAlive || brain.Leader.ObjectState != GameObject.eObjectState.Active)
            {
                _brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                return;
            }

            if (_brain.Body.MaxSpeedBase != brain.Leader.MaxSpeedBase)
                _brain.Body.MaxSpeedBase = brain.Leader.MaxSpeedBase;

            int targetX = brain.Leader.X + brain.FormationOffsetX;
            int targetY = brain.Leader.Y + brain.FormationOffsetY;
            int targetZ = brain.Leader.Z;

            int dx = _brain.Body.X - targetX;
            int dy = _brain.Body.Y - targetY;
            int distanceSquared = dx * dx + dy * dy;

            if (distanceSquared > COMBAT_BREAK_DISTANCE * COMBAT_BREAK_DISTANCE)
            {
                _brain.Body.MoveTo(_brain.Body.CurrentRegionID, targetX, targetY, targetZ, brain.Leader.Heading);
                return;
            }

            if (brain.Leader.IsMoving)
            {
                short moveSpeed = distanceSquared > CATCH_UP_DISTANCE * CATCH_UP_DISTANCE
                    ? (short)(brain.Leader.MaxSpeed * CATCH_UP_SPEED_MULTIPLIER)
                    : (short)brain.Leader.MaxSpeed;

                _brain.Body.WalkTo(new Point3D(targetX, targetY, targetZ), moveSpeed);
            }
            else
            {
                if (distanceSquared > FOLLOW_DISTANCE_CHECK * FOLLOW_DISTANCE_CHECK)
                    _brain.Body.WalkTo(new Point3D(targetX, targetY, targetZ), (short)brain.Leader.MaxSpeed);
                else if (_brain.Body.IsMoving)
                    _brain.Body.StopFollowing();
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
