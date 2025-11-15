using DOL.GS.Spells;

namespace DOL.GS.RealmAbilities
{
    /// <summary>
    /// Custom spell handler for Wrath of Champion that removes distance-based damage falloff
    /// </summary>
    [SpellHandler(eSpellType.WrathOfChampion)]
    public class WrathOfChampionSpellHandler : DirectDamageSpellHandler
    {
        public WrathOfChampionSpellHandler(GameLiving caster, Spell spell, SpellLine line)
            : base(caster, spell, line) { }

        /// <summary>
        /// Override to remove distance falloff - all targets in radius take full damage
        /// </summary>
        protected override double CalculateDistanceFallOff(int distance, int radius)
        {
            return 0; // No falloff - full damage at all distances within radius
        }
    }
}
