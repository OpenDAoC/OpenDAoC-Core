namespace DOL.GS.Spells
{
    /// <summary>
    /// Hybrid (spell-cast-bar) version of Rapid Fire. Unlike Longshot/Volley, Rapid Fire is a plain spec-trained
    /// ability (see 'RapidFireAbilityHandler.cs'), not a purchasable realm ability, so it's granted the same way
    /// as Standard Shot / Critical Shot — via the auto-granted bow-spec spell line, no RA-ownership gating needed.
    ///
    /// The real Rapid Fire's damage reduction ('AttackAction.PrepareRangedAttack's RapidFire case) isn't only an
    /// "early release" penalty: since a Rapid Fire draw is itself half the length of a normal draw
    /// ('RangeAttackComponent.RAPID_FIRE_ATTACK_SPEED_MODIFIER'), even a shot released at the very end of a full
    /// Rapid Fire draw only reaches 50% of a normal draw's elapsed time, and so is always capped at 50%
    /// effectiveness. Our hybrid cast always runs to completion (no early-release concept), so it always fires at
    /// exactly that same 50% floor.
    /// </summary>
    [SpellHandler(eSpellType.HybridRapidFire)]
    public class HybridRapidFireSpellHandler : HybridArcheryShotSpellHandler
    {
        public override int CalculateCastingTime()
        {
            // 'AttackComponent.AttackSpeed()' reads 'RangedAttackType' to apply the Rapid Fire speed modifier
            // (and its lower 900ms floor), so it's flipped for the duration of this single synchronous call only
            // — never left set, so an interrupted cast can't leave a stale Rapid Fire state behind.
            GamePlayer player = (GamePlayer) Caster;
            RangeAttackComponent rangeAttackComponent = player.rangeAttackComponent;
            eRangedAttackType previous = rangeAttackComponent.RangedAttackType;
            rangeAttackComponent.RangedAttackType = eRangedAttackType.RapidFire;
            int castTime = player.attackComponent.AttackSpeed(player.ActiveWeapon);
            rangeAttackComponent.RangedAttackType = previous;
            return castTime;
        }

        protected override void PerformShot(GameLiving target)
        {
            // The real AttackAction.PrepareRangedAttack computes RapidFire effectiveness from elapsed time
            // (relative to RangeAttackComponent.AttackStartTime, which HandOffToRealAttack sets to this cast's
            // own draw start) versus a freshly-recomputed *normal* draw speed for the same weapon — since our
            // RapidFire-scaled draw time is already exactly half that normal speed, this naturally lands on the
            // same 50% floor the hardcoded RAPID_FIRE_ATTACK_SPEED_MODIFIER used to apply manually.
            HandOffToRealAttack(eRangedAttackType.RapidFire);
        }

        public HybridRapidFireSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
    }
}
