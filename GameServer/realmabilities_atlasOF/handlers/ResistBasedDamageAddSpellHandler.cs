using DOL.GS.Spells;

namespace DOL.GS.RealmAbilities
{
    /// <summary>
    /// Damage add spell handler that applies target resists (like Triple Wield)
    /// Used for Rain of Fire, Rain of Ice, and Rain of Annihilation
    /// </summary>
    [SpellHandler(eSpellType.ResistBasedDamageAdd)]
    public class ResistBasedDamageAddSpellHandler : DamageAddSpellHandler
    {
        // Dummy handler for now. Currently unused.
        // Find a way to apply resists without copying the entire damage calculation from the base spell handler.

        public override string ShortDescription => $"{base.ShortDescription} (affected by resists).";

        public ResistBasedDamageAddSpellHandler(GameLiving caster, Spell spell, SpellLine spellLine) : base(caster, spell, spellLine) { }
    }
}
