using DOL.GS.Spells;

namespace DOL.GS
{
    /// <summary>
    /// How much harder an item charge hits once the <see cref="EStandingBonus.ChargeValue"/> realm
    /// standing bonus is taken into account.
    ///
    /// Only a charge discharged from an equipped item qualifies. A potion and a proc cast the same
    /// spells off the same <c>Item_Effects</c> line, so neither the spell line nor the item the
    /// handler was handed can tell the three apart; the only thing that can is the code path that
    /// started the cast, which is why the bonus is stamped onto the handler by
    /// <see cref="GamePlayer.UseItemCharge"/> and nowhere else.
    ///
    /// The spell types listed here are the ones whose magnitude the multiplier actually reaches.
    /// A buff or a debuff is excluded by design; a costume, a summon or a cure has no magnitude to
    /// raise, so a blanket "anything that is not a buff" test would promise more than it delivers.
    /// </summary>
    public static class ChargeValuePolicy
    {
        /// <summary>Applies the bonus to a handler about to discharge <paramref name="spell"/>, if it is owed.</summary>
        public static void Apply(GamePlayer player, Spell spell, ISpellHandler handler)
        {
            if (spell == null || handler is not SpellHandler spellHandler || !AppliesTo(spell.SpellType))
                return;

            if (RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.ChargeValue, value: out double multiplier))
                spellHandler.ChargeEffectiveness = multiplier;
        }

        /// <summary>
        /// Whether a charge of this spell type is worth more to a player holding the bonus. A direct
        /// damage charge that also debuffs is included for its damage alone: the debuff it carries
        /// runs through the buff and debuff effectiveness, which the bonus deliberately leaves alone.
        /// </summary>
        public static bool AppliesTo(eSpellType spellType)
        {
            return spellType is eSpellType.Heal
                or eSpellType.PowerHeal
                or eSpellType.EnduranceHeal
                or eSpellType.DirectDamage
                or eSpellType.DirectDamageWithDebuff
                or eSpellType.DamageOverTime
                or eSpellType.Lifedrain;
        }
    }
}
