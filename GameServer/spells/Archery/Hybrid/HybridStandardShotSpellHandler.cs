using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Hybrid (spell-cast-bar) version of a plain ranged shot. Single target, normal effectiveness, no
    /// cooldown beyond the draw time itself.
    /// </summary>
    [SpellHandler(eSpellType.HybridStandardShot)]
    public class HybridStandardShotSpellHandler : HybridArcheryShotSpellHandler
    {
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

        public HybridStandardShotSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
    }
}
