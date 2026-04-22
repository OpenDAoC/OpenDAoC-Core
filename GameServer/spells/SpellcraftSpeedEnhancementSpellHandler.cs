namespace DOL.GS.Spells
{
	[SpellHandler(eSpellType.SpellcraftSpeedEnhancement)]
	public class SpellcraftSpeedEnhancementSpellHandler : SpeedEnhancementSpellHandler
	{
		public SpellcraftSpeedEnhancementSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

		public override bool HasConflictingEffectWith(ISpellHandler compare)
		{
			if (compare?.Spell == null)
				return false;

			return compare.Spell.SpellType is eSpellType.SpeedEnhancement
				or eSpellType.SpeedGem
				or eSpellType.SpeedOfTheRealm
				or eSpellType.SpellcraftSpeedEnhancement;
		}
	}
}
