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

        private const int FOLLOW_DISTANCE_CHECK = 5; // Distance before squad guard moves to catch up
        private const int CATCH_UP_DISTANCE = 30; // Distance at which guards speed up to catch up
        private const int COMBAT_BREAK_DISTANCE = 3500; // Max distance from leader before returning
        private const float CATCH_UP_SPEED_MULTIPLIER = 1.3f; // Speed multiplier when catching up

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

            // Ensure guard speed matches leader speed
            if (Body.MaxSpeedBase != Leader.MaxSpeedBase)
            {
                Body.MaxSpeedBase = Leader.MaxSpeedBase;
            }

            // Calculate target formation position relative to leader
            int targetX = Leader.X + FormationOffsetX;
            int targetY = Leader.Y + FormationOffsetY;
            int targetZ = Leader.Z;

            // Calculate distance from target formation position
            int dx = Body.X - targetX;
            int dy = Body.Y - targetY;
            int distanceSquared = dx * dx + dy * dy;

            // If we're too far from leader, teleport back to formation position
            if (distanceSquared > COMBAT_BREAK_DISTANCE * COMBAT_BREAK_DISTANCE)
            {
                Body.MoveTo(Body.CurrentRegionID, targetX, targetY, targetZ, Leader.Heading);
                return;
            }

            // If leader is moving, we should follow to maintain formation
            if (Leader.IsMoving)
            {
                // Calculate movement speed based on distance - go faster when catching up
                short moveSpeed;
                if (distanceSquared > CATCH_UP_DISTANCE * CATCH_UP_DISTANCE)
                {
                    // Far behind, use catch-up speed
                    moveSpeed = (short)(Leader.MaxSpeed * CATCH_UP_SPEED_MULTIPLIER);
                }
                else
                {
                    // Close enough, match leader speed
                    moveSpeed = (short)Leader.MaxSpeed;
                }

                // Always move to formation position when leader is moving
                // This ensures continuous updates and tight formation
                Body.WalkTo(new Point3D(targetX, targetY, targetZ), moveSpeed);
            }
            else
            {
                // Leader is stationary
                // If we're not in formation position, move to it
                if (distanceSquared > FOLLOW_DISTANCE_CHECK * FOLLOW_DISTANCE_CHECK)
                {
                    if (!Body.IsMoving)
                    {
                        Body.WalkTo(new Point3D(targetX, targetY, targetZ), (short)Leader.MaxSpeed);
                    }
                }
                else
                {
                    // We're in position and leader is stopped, so we should stop too
                    if (Body.IsMoving)
                        Body.StopFollowing();
                }
            }
        }
    }
}
