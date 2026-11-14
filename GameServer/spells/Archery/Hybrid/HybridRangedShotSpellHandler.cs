using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Language;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Base for every ranged weapon spell (bow archery, crossbow/shortbow Shoot, thrown-weapon Throw):
    /// a real spell cast (cast bar + normal CastingComponent queueing) whose cast time is the player's weapon
    /// draw time. On completion the shot hands off to the real 'AttackComponent'/'AttackAction'/
    /// 'RangeAttackComponent' tick loop the traditional ranged-attack draw already uses (see
    /// 'HandOffToRealAttack') instead of reimplementing target validation, firing, and animation ourselves —
    /// so movement/sitting interrupts, the 15s "too tired" timeout (and its Crossbow exemption), and damage
    /// effectiveness (Critical's level modifier, Rapid Fire's elapsed-time scaling) all come from the exact
    /// same code the traditional draw uses, instead of a parallel reimplementation that can drift from it.
    /// </summary>
    public abstract class HybridRangedShotSpellHandler : SpellHandler
    {
        public override SpellCostType CostType => SpellCostType.Endurance;

        // Overrides the default "You begin casting a X spell!" text with archery-flavored wording, matching
        // the style of 'AtlasOF_VolleyECSEffect.PrepareBow's "You prepare to shoot. ({time}s)" message.
        // '_calculatedCastTime' (set right before this is called, in 'SpellHandler.Tick') is private on the
        // base class, so the draw time is recomputed here instead — deterministic, so this yields the same value.
        //
        // Also appends the same in-range/out-of-range suffix the traditional draw's own "You prepare your X"
        // message includes ('AttackComponent.StartAttack') — checked against the caster's currently-selected
        // target and 'AttackRange', same as the traditional check; omitted entirely when nothing is targeted.
        public override void SendSpellMessages()
        {
            double seconds = CalculateCastingTime() * 0.001;
            GamePlayer player = (GamePlayer) Caster;
            GameLiving target = player.TargetObject as GameLiving;
            string targetMessage = target == null
                ? string.Empty
                : LanguageMgr.GetTranslation(player.Client.Account.Language, player.IsWithinRadius(target, player.attackComponent.AttackRange)
                    ? "GamePlayer.StartAttack.TargetInRange"
                    : "GamePlayer.StartAttack.TargetOutOfRange");

            MessageToCaster($"You prepare a {Spell.Name}. ({seconds:0.0}s{targetMessage})", eChatType.CT_Spell);
        }

        // "...your spell is interrupted!" -> "...your shot is interrupted!"
        protected override string GetSpellInterruptedMessage(GameLiving attacker)
        {
            return $"{attacker.GetName(0, true)} attacks you and your shot is interrupted!";
        }

        // Suppressed: 'SpellHandler.Tick' unconditionally sends this generic, ClientEffect-driven casting
        // animation for every non-instant spell, timed to the cast duration — separate from (and layered on top
        // of) our own 'BowPrepare'/'BowShoot' combat animations. Left enabled, its client-side completion at the
        // end of the cast bar plays a phantom release/shoot animation even when nothing was actually fired yet.
        public override void SendCastAnimation(ushort castTime) { }

        /// <summary>
        /// Which weapon type this shot requires to be active (bow types for archery, Crossbow/Fired for
        /// Shoot, Thrown for Throw).
        /// </summary>
        protected abstract bool IsValidWeapon(eObjectType weaponType);

        // Tick this spell's draw actually started at (captured in CheckBeginCast), used as
        // RangeAttackComponent.AttackStartTime at hand-off time — matches the traditional draw, where
        // AttackStartTime marks the start of the whole draw+wait cycle, not just the "wait" portion. This is
        // what makes Rapid Fire's elapsed-time-based effectiveness formula and the 15s "too tired" timeout
        // (both computed relative to AttackStartTime, inside the real RangeAttackComponent/AttackAction code)
        // line up correctly with our own cast-bar timing.
        private long _drawStartTick;

        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
            if (Caster is not GamePlayer player)
                return false;

            // [BT] GMs/Admins can use (and see) hybrid archery regardless of the kill switch, for testing.
            if (!Properties.ENABLE_HYBRID_ARCHERY && player.Client.Account.PrivLevel < (uint) ePrivLevel.GM)
            {
                MessageToCaster("This ability is temporarily disabled.", eChatType.CT_System);
                return false;
            }

            if (player.ActiveWeaponSlot != eActiveWeaponSlot.Distance || player.ActiveWeapon == null ||
                !IsValidWeapon((eObjectType) player.ActiveWeapon.Object_Type))
            {
                MessageToCaster(LanguageMgr.GetTranslation(player.Client.Account.Language, "Skill.Ability.CannotUse.CriticalShot.NoRangedWeapons"), eChatType.CT_Important);
                return false;
            }

            if (player.IsSitting)
            {
                MessageToCaster(LanguageMgr.GetTranslation(player.Client.Account.Language, "Skill.Ability.CannotUse.CriticalShot.MustBeStanding"), eChatType.CT_YouHit);
                return false;
            }

            // Deliberately not rejecting on 'player.attackComponent.AttackState' here (unlike the traditional
            // draw's own "already firing" guard): HandOffToRealAttack sets it the instant a shot's draw
            // completes, even if that shot is still waiting on a target — rejecting a fresh cast in that window
            // would silently break follow-up/queued shots (their CheckBeginCast runs immediately after the
            // previous shot's draw finishes, almost always while it's still AttackState == true). A new hand-off
            // simply supersedes whatever the previous one was doing once this cast's own draw completes —
            // ServiceObjectId.Register is idempotent, so there's no risk of double-registering with the tick
            // service. Pressing the real ranged-attack button while a hybrid shot is holding still works
            // correctly the other way — AttackComponent.StartAttack already cancels an in-progress spell cast.

            // 'IsAmmoCompatible' only reflects the last call to 'UpdateAmmo', so it must be refreshed here.
            player.rangeAttackComponent.UpdateAmmo(player.ActiveWeapon);

            if (!player.rangeAttackComponent.IsAmmoCompatible)
            {
                MessageToCaster(LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.StartAttack.CantUseQuiver"), eChatType.CT_YouHit);
                return false;
            }

            if (!base.CheckBeginCast(selectedTarget))
                return false;

            _drawStartTick = GameLoop.GameLoopTime;

            // Draw animation for the cast itself; mirrors 'AttackAction.PrepareRangedAttack's initial 'Aim' branch.
            // Skipped if a previous hybrid shot's hold is still active (a queued follow-up starting the instant
            // the previous shot hands off, before it's found a target to fire at): the player is already
            // visibly holding this exact pose, so resending it would just replay the draw/reload animation from
            // the start for no reason — it should look like one continuous hold, not a restart. If the previous
            // shot's own fire animation ends up clobbering the pose shortly after (the BowShoot-cancels-
            // BowPrepare collision), AttackAction's fire sequence repairs it once that's resolved.
            if (!player.attackComponent.AttackState)
                SendDrawAnimation(player);

            return true;
        }

        public override int CalculateCastingTime()
        {
            // Same formula as a normal bow draw.
            return Caster.attackComponent.AttackSpeed(Caster.ActiveWeapon);
        }

        public override int PowerCost(GameLiving target) => 0;

        public override int CalculateEnduranceCost() => 0; // Endurance is charged by the real RangeAttackComponent/PlayerAttackAction pipeline once the shot actually fires.

        public override bool StartSpell(GameLiving target)
        {
            PerformShot(target);
            return true;
        }

        protected abstract void PerformShot(GameLiving target);

        // Stance 0x1A tells the client to hold this pose (looping) rather than play it once and return to idle.
        private static void SendDrawAnimation(GamePlayer player)
        {
            int model = player.ActiveWeapon == null ? 0 : player.ActiveWeapon.Model;

            foreach (GamePlayer playerInRadius in player.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                playerInRadius.Out.SendCombatAnimation(player, null, (ushort) model, 0, playerInRadius.Out.BowPrepare, 0x1A, 0x00, 0x00);
        }

        private const int READY_TO_FIRE_NUDGE_INTERVAL = 2000; // How often we re-attempt a Held shot once a target is available; also the effective throttle on the traditional "must select target"/etc. messages while holding.

        /// <summary>
        /// Hands the "wait for a valid target and fire" tail end of this shot off to the real
        /// AttackComponent/AttackAction/RangeAttackComponent tick loop — the same code the traditional ranged-
        /// attack draw uses once it reaches "fully drawn, attempting to fire". Everything from here on
        /// (target/range/LOS validation and its messages, effectiveness for Critical/Rapid Fire, ammo/endurance
        /// removal, the BowShoot animation, the WeaponAction that applies damage, the movement/sitting
        /// interrupt, and the 15s "too tired" timeout with its Crossbow exemption) is handled by that real code,
        /// not reimplemented here.
        ///
        /// 'RangedAttackState' is set directly to 'Fire' (skipping 'Aim'/'ReadyToFire') since our own cast bar
        /// already covered the draw; 'AttackAction.SkipDrawPhase' skips the corresponding internal "still
        /// drawing" checks so the very next tick evaluates the current target immediately. If that check fails
        /// (no/invalid target), the real code drops back to 'ReadyToFire' and — unlike the traditional draw,
        /// which then waits for an explicit second button press — 'NudgeReadyToFire' periodically flips it back
        /// to 'Fire' so the shot fires automatically as soon as a valid target becomes available, without
        /// requiring a second press (an intentional convenience of the spell version).
        ///
        /// 'PlayerAttackAction.FinalizeRangedAttack' already stops after exactly one shot unless
        /// 'RangedAttackState' is 'AimFireReload' (the traditional "hold to keep firing" state, reached only via
        /// two extra button presses before the shot releases) — we never set that, so there's no risk of an
        /// unwanted auto-repeat loop after this fires.
        /// </summary>
        protected void HandOffToRealAttack(eRangedAttackType rangedAttackType)
        {
            GamePlayer player = (GamePlayer) Caster;
            RangeAttackComponent rangeAttackComponent = player.rangeAttackComponent;
            AttackComponent attackComponent = player.attackComponent;

            rangeAttackComponent.RangedAttackType = rangedAttackType;
            rangeAttackComponent.RangedAttackState = eRangedAttackState.Fire;
            rangeAttackComponent.AttackStartTime = _drawStartTick;
            attackComponent.attackAction.SkipDrawPhase();
            attackComponent.AttackState = true;
            attackComponent.ServiceObjectId.Register();

            NudgeReadyToFire(player);
        }

        /// <summary>
        /// A fresh (non-queued) hybrid cast request arriving while this player already has an unresolved hybrid
        /// hold pending (CastingComponent.CastSpellRequest.StartSkill's "nothing is currently casting" branch,
        /// which — unlike the mid-draw queueing branch — would otherwise start a brand new cast bar/draw
        /// immediately) is almost always a stray re-press: the player pressing the same hotkey again because
        /// their earlier shot's own cast bar already finished and it's now just holding, waiting on a valid
        /// target. Starting an entirely new draw here would be wrong — the traditional draw doesn't restart
        /// either when the ranged-attack button is pressed again while ReadyToFire, it just retries firing. This
        /// does the same: it's called instead of starting the new cast, and simply nudges the existing hold.
        /// </summary>
        public static void RetryPendingHold(GamePlayer player)
        {
            TryNudgeFire(player);
        }

        private static void NudgeReadyToFire(GamePlayer player)
        {
            new ECSGameTimer(player, timer =>
            {
                if (!player.attackComponent.AttackState)
                    return 0; // Fired, timed out, or cancelled (movement/sitting/etc.) — the real system already handled it.

                TryNudgeFire(player);
                return READY_TO_FIRE_NUDGE_INTERVAL;
            }, READY_TO_FIRE_NUDGE_INTERVAL);
        }

        private static void TryNudgeFire(GamePlayer player)
        {
            if (player.rangeAttackComponent.RangedAttackState is eRangedAttackState.ReadyToFire)
                player.rangeAttackComponent.RangedAttackState = eRangedAttackState.Fire;
        }

        /// <summary>
        /// Fires the shot through the normal 'WeaponAction' pipeline directly (same trick
        /// 'AtlasOF_VolleyECSEffect.MakeAttack' uses), instead of the tick-driven hand-off above. Used by Volley,
        /// which fires immediately at a randomly-selected target within its AoE radius rather than waiting on a
        /// single target — there's no "hold and wait" phase for it to hand off.
        /// </summary>
        /// <param name="flightOrigin">Point the projectile travel time is measured from; defaults to 'target' (used by Volley to measure from the ground target instead).</param>
        protected void FireArrow(GameLiving target, eRangedAttackType rangedAttackType, double effectiveness, IPoint3D flightOrigin = null)
        {
            GamePlayer player = (GamePlayer) Caster;
            RangeAttackComponent rangeAttackComponent = player.rangeAttackComponent;
            rangeAttackComponent.RangedAttackType = rangedAttackType;
            rangeAttackComponent.RemoveEnduranceAndAmmoOnShot();

            DbInventoryItem weapon = player.ActiveWeapon;
            DbInventoryItem ammo = rangeAttackComponent.Ammo;
            int attackSpeed = player.attackComponent.AttackSpeed(weapon);
            int ticksToTarget = player.GetDistanceTo(flightOrigin ?? target) * 1000 / RangeAttackComponent.PROJECTILE_FLIGHT_SPEED;
            byte flightDuration = (byte) (ticksToTarget > 350 ? 1 + (ticksToTarget - 350) / 75 : 1);
            int model = weapon == null ? 0 : weapon.Model;

            // Thrown weapons' 'BowShoot' animation doesn't cancel their 'BowPrepare' on its own, and 'BowPrepare'
            // resumes after — matches the special case in 'AttackAction.PrepareRangedAttack'.
            bool cancelPrepareAnimation = weapon != null && (eObjectType) weapon.Object_Type is eObjectType.Thrown;

            foreach (GamePlayer playerInRadius in player.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (cancelPrepareAnimation)
                    playerInRadius.Out.SendInterruptAnimation(player);

                playerInRadius.Out.SendCombatAnimation(player, target, (ushort) model, 0x00, playerInRadius.Out.BowShoot, flightDuration, 0x00, target.HealthPercent);
            }

            new ECSGameTimer(player, timer =>
            {
                AttackComponent attackComponent = player.attackComponent;
                attackComponent.weaponAction = new WeaponAction(player, target, weapon, attackSpeed, effectiveness, 0, rangedAttackType, ammo);
                attackComponent.weaponAction.Execute();
                attackComponent.weaponAction = null;
                return 0;
            }, ticksToTarget);

            rangeAttackComponent.RangedAttackType = eRangedAttackType.Normal;
        }

        protected HybridRangedShotSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
    }
}
