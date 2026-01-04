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
                // If we're too far from formation position, move toward it
                if (distanceSquared > FOLLOW_DISTANCE_CHECK * FOLLOW_DISTANCE_CHECK)
                {
                    // Use WalkTo to continuously follow the moving leader's formation position
                    Body.WalkTo(new Point3D(targetX, targetY, targetZ), (short)Leader.MaxSpeed);
                }
                else if (!Body.IsMoving)
                {
                    // We're close to formation position, start moving to stay with leader
                    Body.WalkTo(new Point3D(targetX, targetY, targetZ), (short)Leader.MaxSpeed);
                }
                // If already moving, the WalkTo in next Think() cycle will update our destination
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
