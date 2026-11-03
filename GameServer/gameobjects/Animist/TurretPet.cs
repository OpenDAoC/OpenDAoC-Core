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

            if (attackTarget is GameLiving livingTarget && !GameServer.ServerRules.IsAllowedToAttack(this, livingTarget, true))
                return;

            if (Brain is IControlledBrain brain)
            {
                if (brain.AggressionState is eAggressionState.Passive)
                    return;
            }

            TargetObject = attackTarget;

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

        public override void Follow(GameObject target, long minDistance, long maxDistance)
        {
            if (Brain is TurretMainPetBrain {Awakened: false}) return;
            base.Follow(target, minDistance, maxDistance);
        }

        public override void StartInterruptTimer(int duration, AttackData.eAttackType attackType, GameLiving attacker)
        {
            // Allow interrupts from player characters, player pets, charmed mobs, and commander subpets only if this is an FnF turret (NPCs cannot interrupt)
            if (Brain is TurretFNFBrain && attacker.IsAlive)
            {
                // Check if attacker is controlled by a player (directly or through ownership chain like subpets through commander)
                bool isPlayerControlled = attacker is GamePlayer ||
                    (attacker is GameNPC npc && npc.Brain is IControlledBrain controlledBrain && controlledBrain.GetLivingOwner() is GamePlayer);

                if (isPlayerControlled)
                {
                    base.StartInterruptTimer(duration, attackType, attacker);
                    return;
                }
            }
            // Don't interrupt turrets (1.90 EU).
            return;
        }
    }
}
