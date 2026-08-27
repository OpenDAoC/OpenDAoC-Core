using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Hybrid shot for ranged weapons Crossbows and Shortbows
    /// (eObjectType.Fired). Single target, normal effectiveness, no cooldown beyond the draw time.
    /// </summary>
    [SpellHandler(eSpellType.HybridShoot)]
    public class HybridShootSpellHandler : HybridRangedShotSpellHandler
    {
        protected override bool IsValidWeapon(eObjectType weaponType) => weaponType is eObjectType.Crossbow or eObjectType.Fired;

        // Shortbow fires arrows, Crossbow fires bolts — each gets its own wording instead of the generic
        public override void SendSpellMessages()
        {
            GamePlayer player = (GamePlayer) Caster;
            double seconds = CalculateCastingTime() * 0.001;

            string ammoWord = (eObjectType) player.ActiveWeapon.Object_Type switch
            {
                eObjectType.Fired => "an arrow",
                eObjectType.Crossbow => "a bolt",
                _ => null
            };

            if (ammoWord == null)
            {
                base.SendSpellMessages();
                return;
            }

            MessageToCaster($"You prepare {ammoWord}. ({seconds:0.0}s)", eChatType.CT_Spell);
        }

        protected override void PerformShot(GameLiving target)
        {
            target = ResolveTargetForFiring();

            if (target == null)
                return;

            FireArrow(target, eRangedAttackType.Normal, 1.0);
        }

        public HybridShootSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
    }
}
