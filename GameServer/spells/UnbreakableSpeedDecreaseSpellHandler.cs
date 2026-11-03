using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.UnbreakableSpeedDecrease)]
    public class UnbreakableSpeedDecreaseSpellHandler : SpeedDecreaseSpellHandler
    {
        public UnbreakableSpeedDecreaseSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        protected override double GetDebuffEffectivenessCriticalModifier()
        {
            // Not sure why unbreakable snares aren't allowed to crit.
            return 1.0;
        }

        // Siege weapons fire downward from walls — the Z floor filter for keep AoE does not apply.
        protected override bool SkipAreaZFilter => Caster is GameSiegeWeapon;

        public override double CalculateSpellResistChance(GameLiving target)
        {
            // Siege weapons (e.g. cauldron of boiling oil) should never be resisted.
            if (Caster is GameSiegeWeapon)
                return 0;
            return base.CalculateSpellResistChance(target);
        }

        public override void OnDirectEffect(GameLiving target)
        {
            // SpellHandler.ApplyEffectOnTarget skips OnDurationEffectApply for AREA-targeted spells,
            // routing to OnDirectEffect instead. But the cauldron's slow is an AREA ground-targeted
            // spell that still needs a duration effect applied. Bridge that gap here.
            if (Caster is not GameSiegeWeapon siege)
                return;

            OnDurationEffectApply(target);

            if (target is GamePlayer targetPlayer)
                targetPlayer.Out.SendMessage("You are ensnared by boiling oil!", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);

            if (siege.Owner != null)
                siege.Owner.Out.SendMessage($"Your boiling oil ensnares {target.GetName(0, false)}!", eChatType.CT_YouHit, eChatLoc.CL_SystemWindow);
        }
    }
}
