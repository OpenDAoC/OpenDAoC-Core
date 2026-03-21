using DOL.GS;

namespace DOL.AI.Brain
{
    public class TurretMainPetTankBrain : TurretMainPetBrain
    {
        public TurretMainPetTankBrain(GameLiving owner) : base(owner) { }

        protected override bool TrustCast(Spell spell, eCheckSpellType type, GameLiving target, bool checkLos)
        {
            // Tank turrets don't check for spells if their target is close, but attack in melee instead.
            // Exception: taunt spells must be cast regardless of melee range so the pet maintains threat.
            if (spell.SpellType != eSpellType.Taunt && Body.IsWithinRadius(target, Body.attackComponent.AttackRange))
            {
                Body.StopCurrentSpellcast();
                Body.StartAttack(target);
                return false;
            }

            Body.StopAttack();
            return base.TrustCast(spell, type, target, checkLos);
        }
    }
}
