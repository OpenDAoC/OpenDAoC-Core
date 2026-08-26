namespace DOL.GS.Spells
{
    /// <summary>
    /// Hybrid ranged shots restricted to real bow weapons (Longbow/Composite Bow/Recurve Bow). See
    /// <see cref="HybridRangedShotSpellHandler"/> for the shared cast-bar/WeaponAction machinery.
    /// </summary>
    public abstract class HybridArcheryShotSpellHandler : HybridRangedShotSpellHandler
    {
        protected override bool IsValidWeapon(eObjectType weaponType) => GlobalConstants.IsBowWeapon(weaponType);

        protected HybridArcheryShotSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
    }
}
