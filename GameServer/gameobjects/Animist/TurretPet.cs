using DOL.AI.Brain;
using DOL.Database;

namespace DOL.GS
{
    public class TurretPet : GameSummonedPet
    {
        public Spell TurretSpell;

        public TurretPet(INpcTemplate template) : base(template) { }

        protected override void BuildAmbientTexts()
        {
            base.BuildAmbientTexts();

            if (ambientTexts.Count>0)
            {
                foreach (DbMobXAmbientBehavior ambientText in ambientTexts)
                    ambientText.Chance /= 5;
            }
        }

        public override void StartAttack(GameObject attackTarget)
        {
            if (attackTarget == null)
                return;

            if (attackTarget is GameLiving livingTarget && GameServer.ServerRules.IsAllowedToAttack(this, livingTarget, true) == false)
                return;

            if (Brain is IControlledBrain brain)
            {
                if (brain.AggressionState == eAggressionState.Passive)
                    return;
            }

            TargetObject = attackTarget;

            if (TargetObject.Realm == 0 || Realm == 0)
                m_lastAttackTickPvE = GameLoop.GameLoopTime;
            else
                m_lastAttackTickPvP = GameLoop.GameLoopTime;

            if (Brain is TurretMainPetTankBrain)
                attackComponent.RequestStartAttack();
        }
        
        public override bool MoveTo(GameLocation loc)
        {
            if (Brain is TurretMainPetBrain {Awakened: false}) return false;
            return base.MoveTo(loc);
        }

        public override bool MoveTo(ushort regionID, int x, int y, int z, ushort heading)
        {
            if (Brain is TurretMainPetBrain {Awakened: false}) return false;
            return base.MoveTo(regionID, x, y, z, heading);
        }

        public override void Follow(GameObject target, int minDistance, int maxDistance)
        {
            if (Brain is TurretMainPetBrain {Awakened: false}) return;
            base.Follow(target, minDistance, maxDistance);
        }

        public override void StartInterruptTimer(int duration, AttackData.eAttackType attackType, GameLiving attacker)
        {
            // Don't interrupt turrets (1.90 EU).
            return;
        }

        public override void OnCastSpellLosCheckFail(GameObject target)
        {
            base.OnCastSpellLosCheckFail(target);

            // This is where FnF turrets with LoS check on aggro enabled clear their list of hidden targets.
            // This can create a delay between attacks in some cases because turrets only ask one target at a time.
            if (Brain is TurretFNFBrain fnfBrain)
                fnfBrain.RemoveFromAggroList(target as GameLiving);
        }
    }
}
