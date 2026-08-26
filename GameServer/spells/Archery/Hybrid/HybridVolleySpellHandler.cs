using System.Collections.Generic;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.GS.RealmAbilities;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Hybrid (spell-cast-bar) version of Volley. The first shot uses the full bow draw time (real cast bar);
    /// like the real RA, up to 4 more successive shots can then be fired in the same barrage at a flat, shorter
    /// prep time, tracked via TempProperties (mirrors 'AtlasOF_VolleyECSEffect.PrepareBow's firstShot/follow-up
    /// split). The shared cooldown with the real 'AtlasOF_Volley' RA is only applied once the whole barrage ends
    /// (5 shots fired, or the player waits too long between shots) — matching 'OnStopEffect', not per shot.
    /// Requires the player to have trained 'AtlasOF_Volley'.
    /// </summary>
    [SpellHandler(eSpellType.HybridVolley)]
    public class HybridVolleySpellHandler : HybridArcheryShotSpellHandler
    {
        private const ushort EFFECT_RADIUS = 350;
        private const int MAX_SHOTS = 5;
        private const int SUCCESSIVE_SHOT_CAST_TIME = 1500; // Matches 'AtlasOF_VolleyECSEffect.PrepareBow's flat follow-up prep time.

        private const string REMAINING_SHOTS_PROPERTY = "HybridVolley_RemainingShots";
        private const string LAST_SHOT_TICK_PROPERTY = "HybridVolley_LastShotTick";

        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
            GamePlayer player = Caster as GamePlayer;

            if (player == null)
                return false;

            AtlasOF_Volley volley = player.GetAbility<AtlasOF_Volley>();

            if (player.Level < 40 || volley == null)
            {
                MessageToCaster("You haven't learned Volley.", eChatType.CT_System);
                return false;
            }

            // Mid-barrage shots aren't blocked by the cooldown, since it's only applied once the barrage ends.
            if (!IsWithinBarrage(player))
            {
                int disabledDuration = player.GetSkillDisabledDuration(volley);

                if (disabledDuration > 0)
                {
                    MessageToCaster($"You must wait {disabledDuration / 1000 + 1} seconds to use this ability.", eChatType.CT_System);
                    return false;
                }
            }

            if (!player.GroundTarget.IsValid)
            {
                MessageToCaster("You must have a ground target to use Volley!", eChatType.CT_SpellResisted);
                return false;
            }

            if (player.IsWithinRadius(player.GroundTarget, AtlasOF_Volley.GetMinAttackRange(player.Realm)))
            {
                MessageToCaster("Your ground target is too close to use Volley!", eChatType.CT_System);
                return false;
            }

            if (!player.IsWithinRadius(player.GroundTarget, AtlasOF_Volley.GetMaxAttackRange(player.Realm)))
            {
                MessageToCaster("Your ground target is too far away to use Volley!", eChatType.CT_System);
                return false;
            }

            return base.CheckBeginCast(selectedTarget);
        }

        public override int CalculateCastingTime()
        {
            return IsWithinBarrage((GamePlayer) Caster) ? SUCCESSIVE_SHOT_CAST_TIME : base.CalculateCastingTime();
        }

        // The real ability only announces the draw on the first shot ("You prepare to unleash a volley of
        // arrows!" + the generic prepare/time line); successive shots draw silently, with the arrows-remaining
        // count reported after each shot fires instead (see 'PerformShot').
        public override void SendSpellMessages()
        {
            if (IsWithinBarrage((GamePlayer) Caster))
                return;

            MessageToCaster("You prepare to unleash a volley of arrows!", eChatType.CT_System);
            base.SendSpellMessages();
        }

        protected override void PerformShot(GameLiving target)
        {
            GamePlayer player = (GamePlayer) Caster;
            bool successiveShot = IsWithinBarrage(player);
            int remainingShots = successiveShot ? player.TempProperties.GetProperty<int>(REMAINING_SHOTS_PROPERTY) : MAX_SHOTS;

            ShowVolleyEffect(player);
            List<GameLiving> potentialTargets = VolleyTargeting.SelectTargets(player, EFFECT_RADIUS);

            if (potentialTargets.Count <= 0)
            {
                MessageToCaster("Your shot sails clear of all targets!", eChatType.CT_System);
                player.rangeAttackComponent.RangedAttackType = eRangedAttackType.Volley;
                player.rangeAttackComponent.RemoveEnduranceAndAmmoOnShot();
                player.rangeAttackComponent.RangedAttackType = eRangedAttackType.Normal;
            }
            else
            {
                GameLiving selectedTarget = potentialTargets[Util.Random(0, potentialTargets.Count - 1)];
                // Arc-to-ground-point timing, matching the real Volley's flight time (not the distance to the picked target).
                FireArrow(selectedTarget, eRangedAttackType.Volley, 1.0, player.GroundTarget);
            }

            remainingShots--;

            if (remainingShots <= 0)
            {
                // Barrage complete: only now does the shared cooldown with the real RA button start.
                player.TempProperties.RemoveProperty(REMAINING_SHOTS_PROPERTY);
                player.TempProperties.RemoveProperty(LAST_SHOT_TICK_PROPERTY);
                player.GetAbility<AtlasOF_Volley>()?.DisableSkill(player);
                MessageToCaster("Your volley is finished!", eChatType.CT_System);
            }
            else
            {
                player.TempProperties.SetProperty(REMAINING_SHOTS_PROPERTY, remainingShots);
                player.TempProperties.SetProperty(LAST_SHOT_TICK_PROPERTY, GameLoop.GameLoopTime);
                MessageToCaster($"You have {remainingShots} arrows to be drawn!", eChatType.CT_System);
            }
        }

        private static bool IsWithinBarrage(GamePlayer player)
        {
            if (player.TempProperties.GetProperty<int>(REMAINING_SHOTS_PROPERTY) <= 0)
                return false;

            long lastShotTick = player.TempProperties.GetProperty<long>(LAST_SHOT_TICK_PROPERTY);
            return GameLoop.GameLoopTime - lastShotTick < RangeAttackComponent.MAX_DRAW_DURATION;
        }

        private static void ShowVolleyEffect(GamePlayer player)
        {
            VolleyMob mob = new();
            mob.X = player.GroundTarget.X;
            mob.Y = player.GroundTarget.Y;
            mob.Z = player.GroundTarget.Z;
            mob.Level = player.Level;
            mob.CurrentRegion = player.CurrentRegion;
            mob.RespawnInterval = -1;
            mob.AddToWorld();
        }

        public HybridVolleySpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
    }
}
