using DOL.GS;
using DOL.GS.Keeps;

namespace DOL.AI.Brain
{
    /// <summary>
    /// Brain for squad guards that follow a relic knight leader
    /// </summary>
    public class RelicSquadGuardBrain : KeepGuardBrain
    {
        /// <summary>
        /// The relic knight this squad guard follows
        /// </summary>
        public GuardFighterRK Leader { get; set; }

        /// <summary>
        /// Formation offset from leader
        /// </summary>
        public int FormationOffsetX { get; set; }
        public int FormationOffsetY { get; set; }

        private const int FOLLOW_DISTANCE_CHECK = 350; // Distance before squad guard moves to catch up
        private const int COMBAT_BREAK_DISTANCE = 2500; // Max distance from leader before returning

        public RelicSquadGuardBrain(GuardFighterRK leader, int offsetX, int offsetY) : base()
        {
            Leader = leader;
            FormationOffsetX = offsetX;
            FormationOffsetY = offsetY;
        }

        public override void Think()
        {
            base.Think();

            // If we have aggro or are in combat, let the base brain handle it
            if (HasAggro || Body.InCombat)
                return;

            // If leader is null or not alive, don't follow
            if (Leader == null || !Leader.IsAlive || Leader.ObjectState != GameObject.eObjectState.Active)
                return;

            // Don't follow if we're too far from leader (probably in different area or respawning)
            if (!Body.IsWithinRadius(Leader, COMBAT_BREAK_DISTANCE))
                return;

            // If leader is moving on a path, follow in formation
            if (Leader.IsMovingOnPath)
            {
                // Calculate target position with formation offset
                int targetX = Leader.X + FormationOffsetX;
                int targetY = Leader.Y + FormationOffsetY;
                int targetZ = Leader.Z;

                // Check if we need to move to maintain formation
                int distanceSquared = (Body.X - targetX) * (Body.X - targetX) + (Body.Y - targetY) * (Body.Y - targetY);

                if (distanceSquared > FOLLOW_DISTANCE_CHECK * FOLLOW_DISTANCE_CHECK)
                {
                    // Move to formation position if not already moving on path
                    if (!Body.IsMovingOnPath)
                    {
                        Body.CurrentWaypoint = Leader.CurrentWaypoint;
                        Body.MoveOnPath((short)Leader.MaxSpeed);
                    }
                }
                else if (!Body.IsMovingOnPath && Leader.IsMovingOnPath)
                {
                    // We're close to formation position, start moving on path to stay with leader
                    Body.CurrentWaypoint = Leader.CurrentWaypoint;
                    Body.MoveOnPath((short)Leader.MaxSpeed);
                }
            }
            else
            {
                // Leader stopped moving on path, we should stop too
                if (Body.IsMovingOnPath)
                {
                    Body.StopMovingOnPath();
                }

                // If we're not in formation position while stationary, move to it
                int targetX = Leader.X + FormationOffsetX;
                int targetY = Leader.Y + FormationOffsetY;
                int distanceSquared = (Body.X - targetX) * (Body.X - targetX) + (Body.Y - targetY) * (Body.Y - targetY);

                if (distanceSquared > FOLLOW_DISTANCE_CHECK * FOLLOW_DISTANCE_CHECK && !Body.IsMoving)
                {
                    Body.PathTo(new Point3D(targetX, targetY, Leader.Z), (short)Leader.MaxSpeed);
                }
            }
        }
    }
}
