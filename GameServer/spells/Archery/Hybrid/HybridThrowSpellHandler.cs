using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Hybrid (spell-cast-bar) shot for thrown weapons (eObjectType.Thrown). Single target, normal
    /// effectiveness, no cooldown beyond the draw time.
    /// </summary>
    [SpellHandler(eSpellType.HybridThrow)]
    public class HybridThrowSpellHandler : HybridRangedShotSpellHandler
    {
        protected override bool IsValidWeapon(eObjectType weaponType) => weaponType is eObjectType.Thrown;

        // "You prepare a Throw." -> throw-flavored wording instead of the shared "shot" phrasing.
        public override void SendSpellMessages()
        {
            double seconds = CalculateCastingTime() * 0.001;
            MessageToCaster($"You ready your weapon to throw. ({seconds:0.0}s)", eChatType.CT_Spell);
        }

        protected override string GetSpellInterruptedMessage(GameLiving attacker)
        {
            return $"{attacker.GetName(0, true)} attacks you and your throw is interrupted!";
        }

        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
            if (!base.CheckBeginCast(selectedTarget))
                return false;

            GamePlayer player = (GamePlayer) Caster;

            if (Target == null || !player.IsWithinRadius(Target, player.attackComponent.AttackRange))
            {
                MessageToCaster("Your target is out of range!", eChatType.CT_SpellResisted);
                return false;
            }

            return true;
        }

        protected override void PerformShot(GameLiving target)
        {
            FireArrow(target, eRangedAttackType.Normal, 1.0);
        }

        public HybridThrowSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
    }
}
