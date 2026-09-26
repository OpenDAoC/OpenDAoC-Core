using System;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Reads the scouting report of the last scout post a Bannerlord helped capture, from anywhere in
    /// its zone and without going back to click the banner. It gives the report alone, never the
    /// capture's speed buff, and only once per capture; the rules for when the claim is still good
    /// live in <see cref="BannerlordPolicy"/>. The unsworn spell has a flat cast time that no amount
    /// of casting speed shortens, and the sworn one is instant.
    /// </summary>
    [SpellHandler(eSpellType.BannerlordScoutReport)]
    public class BannerlordScoutReportSpellHandler : SpellHandler
    {
        public BannerlordScoutReportSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        public override int CalculateCastingTime()
        {
            return Spell.CastTime;
        }

        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
            return CheckScoutCharge() && base.CheckBeginCast(selectedTarget);
        }

        public override bool CheckEndCast(GameLiving target)
        {
            return CheckScoutCharge() && base.CheckEndCast(target);
        }

        public override void ApplyEffectOnTarget(GameLiving target)
        {
            if (Caster is not GamePlayer player)
                return;

            if (!BannerlordPolicy.TryUseScoutCharge(player: player, reason: out string reason))
            {
                MessageToCaster(reason, eChatType.CT_SpellResisted);
                return;
            }

            ScoutingPostService.Instance.DisplayScoutReport(player);

            // A remote report is still a report: it starts the same cooldown a banner click does and
            // holds the reader out of stealth the same way.
            player.TempProperties.SetProperty(GameScoutingPost.SCOUT_REPORT_COOLDOWN, DateTime.Now);
            GameScoutingPost.ApplyStealthPrevention(player);
        }

        public override bool HasConflictingEffectWith(ISpellHandler compare)
        {
            return false;
        }

        private bool CheckScoutCharge()
        {
            if (Caster is not GamePlayer player)
                return false;

            if (BannerlordPolicy.CanUseScoutCharge(player: player, reason: out string reason))
                return true;

            MessageToCaster(reason, eChatType.CT_SpellResisted);
            return false;
        }
    }
}
