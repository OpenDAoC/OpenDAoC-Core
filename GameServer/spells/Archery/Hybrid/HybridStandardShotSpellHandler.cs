namespace DOL.GS.Spells
{
    /// <summary>
    /// Hybrid (spell-cast-bar) version of a plain ranged shot. Single target, normal effectiveness, no
    /// cooldown beyond the draw time itself.
    /// </summary>
    [SpellHandler(eSpellType.HybridStandardShot)]
    public class HybridStandardShotSpellHandler : HybridArcheryShotSpellHandler
    {
        protected override void PerformShot(GameLiving target)
        {
            target = ResolveTargetForFiring();

            if (target == null)
                return;

            FireArrow(target, eRangedAttackType.Normal, 1.0);
        }

        public HybridStandardShotSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
    }
}
