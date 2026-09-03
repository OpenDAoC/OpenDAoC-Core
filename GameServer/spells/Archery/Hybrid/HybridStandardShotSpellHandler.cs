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
            HandOffToRealAttack(eRangedAttackType.Normal);
        }

        public HybridStandardShotSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
    }
}
