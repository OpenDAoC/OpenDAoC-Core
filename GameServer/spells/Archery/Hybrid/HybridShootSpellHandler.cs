using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Hybrid (spell-cast-bar) shot for ranged weapons outside the archery-class bow lines: Crossbow and
    /// Shortbow (eObjectType.Fired). Single target, normal effectiveness, no cooldown beyond the draw time.
    /// </summary>
    [SpellHandler(eSpellType.HybridShoot)]
    public class HybridShootSpellHandler : HybridRangedShotSpellHandler
    {
        protected override bool IsValidWeapon(eObjectType weaponType) => weaponType is eObjectType.Crossbow or eObjectType.Fired;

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

        public HybridShootSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
    }
}
