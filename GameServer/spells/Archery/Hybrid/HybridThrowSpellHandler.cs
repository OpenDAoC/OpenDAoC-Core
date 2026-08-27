using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Spell for thrown weapons (eObjectType.Thrown). Single target, normal
    /// effectiveness, no cooldown beyond the draw time.
    /// </summary>
    [SpellHandler(eSpellType.HybridThrow)]
    public class HybridThrowSpellHandler : HybridRangedShotSpellHandler
    {
        protected override bool IsValidWeapon(eObjectType weaponType) => weaponType is eObjectType.Thrown;


        public override void SendSpellMessages()
        {
            double seconds = CalculateCastingTime() * 0.001;
            MessageToCaster($"You ready your weapon to throw. ({seconds:0.0}s)", eChatType.CT_Spell);
        }

        protected override string GetSpellInterruptedMessage(GameLiving attacker)
        {
            return $"{attacker.GetName(0, true)} attacks you and your throw is interrupted!";
        }

        protected override void PerformShot(GameLiving target)
        {
            target = ResolveTargetForFiring();

            if (target == null)
                return;

            FireArrow(target, eRangedAttackType.Normal, 1.0);
        }

        public HybridThrowSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
    }
}
