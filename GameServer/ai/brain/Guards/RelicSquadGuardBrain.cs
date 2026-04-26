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
            // Pin SpawnPoint to the guard's OWN current position before the FSM runs.
            // IsNearSpawn checks IsWithinRadius(SpawnPoint, 25). If SpawnPoint were pinned to
            // the formation slot instead, a guard that is trailing behind the moving leader
            // (even by 30+ units) would see !IsNearSpawn → RETURN_TO_SPAWN → ClearAggroList()
            // every single tick, and CheckProximityAggro() would never be reached.
            // By pinning to the guard's own coords, IsNearSpawn is always true, so IDLE always
            // proceeds to CheckProximityAggro(). Formation movement is handled after base.Think().
            if (Leader != null && Leader.IsAlive && Leader.ObjectState == GameObject.eObjectState.Active)
                Body.SpawnPoint = new Point3D(Body.X, Body.Y, Body.Z);

            base.Think();

            // If we have aggro or are in combat, let the base brain handle it
            if (HasAggro || Body.InCombat)
                return;

            // If leader is null or not alive, don't follow
            if (Leader == null || !Leader.IsAlive || Leader.ObjectState != GameObject.eObjectState.Active)
                return;

            // Ensure guard speed matches leader speed
            if (Body.MaxSpeedBase != Leader.MaxSpeedBase)
                Body.MaxSpeedBase = Leader.MaxSpeedBase;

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

            if (Leader.IsMoving)
            {
                short moveSpeed = distanceSquared > CATCH_UP_DISTANCE * CATCH_UP_DISTANCE
                    ? (short)(Leader.MaxSpeed * CATCH_UP_SPEED_MULTIPLIER)
                    : (short)Leader.MaxSpeed;

                Body.WalkTo(new Point3D(targetX, targetY, targetZ), moveSpeed);
            }
            else
            {
                if (distanceSquared > FOLLOW_DISTANCE_CHECK * FOLLOW_DISTANCE_CHECK)
                    Body.WalkTo(new Point3D(targetX, targetY, targetZ), (short)Leader.MaxSpeed);
                else if (Body.IsMoving)
                    Body.StopFollowing();
            }
        }
    }
}
