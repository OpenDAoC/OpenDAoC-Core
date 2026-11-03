using DOL.GS;

namespace DOL.AI.Brain
{
    /// <summary>Uses the Lord's spawn-based target leash without changing camp guard AI.</summary>
    public class CampSiegeMerchantBrain : CampDefenderBrain
    {
        public CampSiegeMerchantBrain() : base(GameCampSiegeMerchant.AGGRO_RADIUS) { }

        protected override GameLiving CalculateNextAttackTarget()
        {
            if (Body == null || Body.TetherRange <= 0)
                return base.CalculateNextAttackTarget();

            GameLiving target;
            while ((target = base.CalculateNextAttackTarget()) != null)
            {
                if (target.CurrentRegionID == Body.CurrentRegionID
                    && target.IsWithinRadius(Body.SpawnPoint, Body.TetherRange))
                    return target;

                RemoveFromAggroList(target);
            }

            return null;
        }
    }
}
