using DOL.GS.PacketHandler;
using DOL.GS.RealmAbilities;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Hybrid (spell-cast-bar) version of Longshot. Requires the player to have trained the real
    /// 'AtlasOF_Longshot' RA, and shares its cooldown so it can't be alternated with the RA button
    /// to bypass the reuse timer. No damage bonus (matches the RA: only the range-restriction bypass).
    /// </summary>
    [SpellHandler(eSpellType.HybridLongshot)]
    public class HybridLongshotSpellHandler : HybridArcheryShotSpellHandler
    {
        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
            GamePlayer player = Caster as GamePlayer;

            if (player == null)
                return false;

            AtlasOF_Longshot longshot = player.GetAbility<AtlasOF_Longshot>();

            if (player.Level < 40 || longshot == null)
            {
                MessageToCaster("You haven't learned Longshot.", eChatType.CT_System);
                return false;
            }

            int disabledDuration = player.GetSkillDisabledDuration(longshot);

            if (disabledDuration > 0)
            {
                MessageToCaster($"You must wait {disabledDuration / 1000 + 1} seconds to use this ability.", eChatType.CT_System);
                return false;
            }

            return base.CheckBeginCast(selectedTarget);
        }

        protected override void PerformShot(GameLiving target)
        {
            GamePlayer player = (GamePlayer) Caster;

            // Shares the cooldown with the real RA button. Applied now (matching when the real RA's own cooldown
            // starts — on activation, not on a confirmed hit) since HandOffToRealAttack no longer gives us a
            // callback for "the shot actually fired".
            player.GetAbility<AtlasOF_Longshot>()?.DisableSkill(player);

            HandOffToRealAttack(eRangedAttackType.Long);
        }

        public HybridLongshotSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
    }
}
