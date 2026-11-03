namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.CureNearsightFixed)]
    public class CureNearsightFixedSpellHandler : RemoveSpellEffectHandler
    {
        public override string ShortDescription => $"All nearsight effects are removed from the target. This spell's cast time is not influenced by stats{GetFrequencyAndDurationSuffix()}.";

        public CureNearsightFixedSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line)
        {
            m_spellTypesToRemove = ["Nearsight", "Silence"];
        }

        public override int CalculateCastingTime()
        {
            return Spell.CastTime;
        }
    }
}
